using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;

// Неизменяемый снимок черновика и параметры отдельных траекторий.
// Сборка прогноза и реального залпа проходит через один оператор Group.
internal sealed class BarrelProgram
{
    internal readonly struct Lane
    {
        internal readonly Vector3 offset,size;
        internal readonly int section;
        internal Lane(float x,float y,float width,float depth,float z=0,int section=-1)
        {offset=new Vector3(x,y,z);size=new Vector3(width,width,depth);this.section=section;}
    }
    internal struct Trail
    {
        internal byte id;
        internal float amount;
        internal int gap,shift;
        internal GraphShape shape;
    }
    internal readonly GunGraph graph;
    internal readonly MaterialTree materials;
    internal HashSet<byte> installed=new();
    internal readonly Dictionary<int,(int count,float power,float volumeScale)> stages=new();
    internal readonly Dictionary<int,string> overrides=new();
    internal readonly Dictionary<int,List<BarrelProgram>> baked=new();
    internal Lane[] lanes=Array.Empty<Lane>();
    internal GraphShape basis;
    GraphShape launchedShape;
    internal GraphShape Shape=>launchedShape??=new(){lanes=lanes,sphere=sphere,roll=roll};
    internal Dictionary<int,GraphShape> constantShapes;
    HashSet<int> sharedGroups;
    internal Node contact,fire,root,queue;
    internal Node[] observers=Array.Empty<Node>();
    internal int count=1,ticks=1,tick=1;
    internal float power=32,mass,speed=160,spread,roll,sine,interval,volume,volumeScale=1,damage=100,seconds,area,series;
    internal float gravity=8,radius=1,kick=1,coating=1,frequency=1,duration=1,stable=1,elasticity=1;
    internal float phase,hz,plane,loss,turn,returnAt;
    internal int size=1,bounces,through,durability;
    internal bool sphere,spiral,once,variable,usesPrint;
    internal byte material;
    internal Vector3 bearing=Vector3.forward,offset,goal;
    internal Node seek;
    internal List<Trail> trails=new();
    internal GunRun run;
    GunValues values;
    internal GunResult parameters;
    HashSet<int> sampled;
    internal int branch;
    internal float priorVolume;
    bool randomBranches;
    int variableSource;
    bool variesByBranch;
    internal float ContactPower {get;private set;}
    internal float lowPower=float.PositiveInfinity,highPower,lowMass=float.PositiveInfinity,highMass;
    List<BarrelProgram> first;
    internal BarrelProgram AtTrigger(GunRun state,int number)
    {
        var p=(BarrelProgram)MemberwiseClone();p.run=state;p.tick=number;
        if(usesPrint && state.owner.print!=null)
        {
            p.lanes=state.owner.print;p.sphere=false;p.roll=0;p.launchedShape=null;
        }
        return p;
    }
    BarrelProgram(GunGraph g,MaterialTree materials){graph=g;this.materials=materials;}
    internal static string Compile(GunGraph g,MaterialTree materials,out BarrelProgram result)
    {
        result=null;
        string err=g.Validate();
        if(err!=null)return err;
        var program=new BarrelProgram(g.Copy(),materials){randomBranches=g.nodes.Exists(n=>n.kind==K.Random && n.interval==2)};
        foreach(var n in g.nodes)if(n.kind>=K.Water)
        {
            if(!materials.ids.TryGetValue(n.kind,out var id) || id==0)return n.Def.name+" · отсутствует в библиотеке";
            program.installed.Add(id);
        }
        try{program.Build();program.MarkOverrides();}
        catch(InvalidOperationException ex){return ex.Message;}
        result=program;return null;
    }
    // Проверяем только пути, реально собранные для запуска. После Join каждая
    // ветвь хранит свои параметры, а Fuse заново задаёт курс группы.
    void MarkOverrides()
    {
        K? Field(Node n)=>n.kind switch
        {
            K.Gravity or K.Radius or K.Kick or K.Durability or K.Elasticity or K.Stabilize or
                K.Coating or K.Frequency or K.Duration=>n.kind,
            K.Sine or K.Spiral=>K.Sine,
            K.Seek or K.Return=>K.Seek,
            K.Bounce or K.Through=>K.Bounce,
            K.Scatter or K.Fan or K.Circle or K.Converge when n.links[1]!=0 || stages[n.id].count>1=>K.Scatter,
            _=>null
        };
        var seen=new HashSet<int>();
        foreach(var current in graph.nodes)
        {
            if(!stages.ContainsKey(current.id) || Field(current) is not K field)continue;
            seen.Clear();
            void Trace(int wire)
            {
                var previous=graph.Find(wire);
                // У Split первый вычисленный выход может быть пустым, второй
                // при этом читается из кэша без собственной записи в stages.
                if(previous==null || !seen.Add(previous.id) ||
                    previous.kind!=K.Split && !stages.ContainsKey(previous.id))return;
                if(field==K.Scatter && previous.kind==K.Fuse)return;
                if(Field(previous)==field)
                {
                    overrides[previous.id]=$"«{current.Def.name}» задаёт новое значение дальше в этой ветви.";
                    return;
                }
                Trace(previous.links[0]);
                if(previous.kind==K.Join)Trace(previous.links[1]);
            }
            Trace(current.links[0]);
        }
    }
    internal Vector3 Axis(int index,Vector3 forward)
    {
        var dir=first==null?bearing:first[index].bearing;
        return Quaternion.LookRotation(forward)*dir;
    }
    BarrelProgram CopyLane()
    {
        var p=(BarrelProgram)MemberwiseClone();
        p.trails=new List<Trail>(trails);
        return p;
    }
    // У каждой траектории своя цепочка. Копии делят уже записанный хвост.
    // Между запуском и касанием память и показания датчиков могут измениться.
    void CaptureParameter(GunValues v,Node n,int value)
    {
        parameters=new GunResult{parent=parameters??v.frame.data,id=n.id,number=value};
    }
    // Равенство максимумов в прогнозе не гарантирует равенства при слиянии.
    // Учитываем источник, действие и, для относительной операции, базу.
    void TrackInput(Node n,int port)
    {
        variableSource=HashCode.Combine(variableSource,n.kind,port,n.links[port]);
        for(int i=0;i<n.Def.settings.Count;i++)
        {
            if(n.Def.settings[i].input!=port)continue;
            var op=n.Operation(port,graph.Input(n,port));
            variableSource=HashCode.Combine(variableSource,op,op==GunGraph.Op.Set?0:n.values[i]);
            break;
        }
    }
    // «Сила» и «Пробитие» уже учтены в энергии сечения. «Урон» действует только на живую цель.
    internal float tissueMultiplier=1;
    void Portion(float scale)
    {
        power*=scale;volumeScale*=scale;damage*=scale;
        for(int i=0;i<trails.Count;i++){var t=trails[i];t.amount*=scale;trails[i]=t;}
    }
    void CheckPower(Node n)
    {
        if(power>512 || speed>960 || damage>1600 || volumeScale>32 || size>3)
            throw new InvalidOperationException(n.Def.name+" · предел силы 512, скорости 960, множителя объёма 32, урона 1600, размера 3");
    }
    static bool Same(BarrelProgram a,BarrelProgram b)
    {
        if(a.variableSource!=b.variableSource || a.tissueMultiplier!=b.tissueMultiplier || a.power!=b.power || a.damage!=b.damage || a.volumeScale!=b.volumeScale || a.speed!=b.speed ||
            a.gravity!=b.gravity || a.size!=b.size || a.seek?.kind!=b.seek?.kind || a.goal!=b.goal || a.turn!=b.turn || a.once!=b.once || a.returnAt!=b.returnAt || a.seek?.links[1]!=b.seek?.links[1] || a.sine!=b.sine || a.spiral!=b.spiral ||
            a.bounces!=b.bounces || a.through!=b.through || a.trails.Count!=b.trails.Count || a.kick!=b.kick ||
            a.radius!=b.radius || a.coating!=b.coating || a.frequency!=b.frequency || a.duration!=b.duration ||
            a.elasticity!=b.elasticity || a.stable!=b.stable || a.durability!=b.durability || a.loss!=b.loss ||
            a.hz!=b.hz || a.phase!=b.phase || a.plane!=b.plane)return false;
        for(int i=0;i<a.trails.Count;i++)
        {
            var x=a.trails[i];var y=b.trails[i];
            if(x.id!=y.id || x.amount!=y.amount || x.gap!=y.gap || x.shift!=y.shift ||
               x.shape!=y.shape && (x.shape==null || !x.shape.Same(y.shape)))return false;
        }
        return true;
    }
    void Pattern(Node n,GunValues v,int index,int total,GraphShape pattern)
    {
        if(total<=1 && n.links[1]==0)return;
        spread=v.Set(n,0)*.01f;
        float radius=Mathf.Tan(spread*Mathf.Deg2Rad);
        Vector3 d;
        if(total==1)d=default;
        else if(pattern!=null && pattern.lanes.Length>0)
        {
            float extent=0;
            foreach(var l in pattern.lanes)extent=Mathf.Max(extent,l.offset.x*l.offset.x+l.offset.y*l.offset.y);
            int k=total>=pattern.lanes.Length?index%pattern.lanes.Length:Mathf.RoundToInt(index*(pattern.lanes.Length-1f)/(total-1));
            d=Quaternion.AngleAxis(pattern.roll,Vector3.forward)*pattern.lanes[k].offset;
            d.z=0;d*=radius/Mathf.Max(.001f,Mathf.Sqrt(extent));
        }
        else if(n.kind==K.Scatter)
        {
            int j=index-total%2;
            float a=j/2*2.39996323f;
            float r=j<0?0:radius*Mathf.Sqrt((j/2+1f)/(total/2))*(j%2==0?1:-1);
            d=new Vector3(Mathf.Cos(a)*r,Mathf.Sin(a)*r,0);
        }
        else if(n.kind==K.Fan)d=Vector3.right*(radius*(2f*index/(total-1)-1));
        else d=Quaternion.AngleAxis(360f*index/total,Vector3.forward)*Vector3.right*radius;
        int angle=v.Set(n,1);
        if(angle!=0)d=Quaternion.AngleAxis(angle,Vector3.forward)*d;
        var target=v.Vector(n,1)-v.frame.point;
        Vector3 aim=n.links[1]==0 || target.sqrMagnitude<.001f?Vector3.forward*16:Quaternion.Inverse(v.Rotation)*target;
        d=Quaternion.FromToRotation(Vector3.forward,aim.normalized)*d;
        if(n.kind==K.Converge){offset=Vector3.ClampMagnitude(d*aim.magnitude,12);bearing=(aim-offset).normalized;}
        else bearing=(aim.normalized+d).normalized;
    }
    List<BarrelProgram> Group(GunValues v,int wire,Dictionary<int,List<BarrelProgram>> cache)
    {
        if(wire==0)return new(){new BarrelProgram(graph,materials){installed=installed}};
        // Сохранённая ветвь не участвует в дальнейших изменениях. Это относится
        // и к первому читателю каждого из двух выходов разделителя.
        if(cache.TryGetValue(wire,out var saved))
        {
            var copies=saved.ConvertAll(p=>p.CopyLane());
            if(randomBranches && v.world!=null && sharedGroups!=null && sharedGroups.Contains(wire))
                foreach(var copy in copies)copy.values=v.Fork(copy.parameters);
            return copies;
        }
        var n=graph.Find(wire);
        var list=Group(v,n.links[0],cache);
        int x=v.Set(n,0);
        bool capture=v.world!=null && sampled!=null && sampled.Contains(n.id);
        if(n.kind is K.Divide or K.Multiply)
        {
            if(list.Count*x>128)throw new InvalidOperationException(n.Def.name+" · больше 128 снарядов");
            var copies=new List<BarrelProgram>(list.Count*x);
            // Для переменного делителя максимум числа долей и максимум силы
            // одной доли достигаются на противоположных концах диапазона.
            bool varyingDivisor=v.world==null && n.kind==K.Divide && v.Variable(n,0);
            int divisor=varyingDivisor?v.Bounds(n,0).min:x;
            foreach(var p in list)
            {
                if(capture)p.CaptureParameter(v,n,x);
                if(varyingDivisor)p.TrackInput(n,n.Def.settings[0].input);
                if(n.kind==K.Divide)p.Portion(1f/divisor);
                for(int j=0;j<x;j++)
                {
                    var copy=p.CopyLane();
                    if(randomBranches && v.world!=null)copy.values=v.Fork(p.parameters);
                    copies.Add(copy);
                }
            }
            list=copies;
        }
        else if(n.kind==K.Split)
        {
            var a=new List<BarrelProgram>();var b=new List<BarrelProgram>();
            for(int i=0;i<list.Count;i++)
            {
                bool choose=x switch{1=>(i+1)%n.interval==0,2=>i<n.interval,3=>CellRules.RuleBook.Mix((uint)(i+n.values[2]*277))%2==0,_=>(i&1)==1};
                (choose?a:b).Add(list[i]);
            }
            cache[n.id]=a;cache[n.Wire(1)]=b;
            list=cache[wire].ConvertAll(p=>p.CopyLane());
        }
        else if(n.kind==K.Join)
        {
            list.AddRange(Group(v,n.links[1],cache));
            if(randomBranches && v.world!=null)foreach(var p in list)p.values??=v.Fork(p.parameters);
            if(list.Count>128)throw new InvalidOperationException("Собрать группу · больше 128 снарядов");
        }
        else if(n.kind==K.Fuse && list.Count>0)
        {
            var a=list[0];
            foreach(var b in list)if(list.Count>1 && (b.variesByBranch || !Same(a,b)))throw new InvalidOperationException("Слияние · нужны одинаковые характеристики");
            a.Portion(list.Count);a.bearing=Vector3.forward;a.offset=default;a.spread=0;
            list=new(){a};
        }
        else for(int i=0;i<list.Count;i++)
        {
            var p=list[i];
            var inputs=p.values??v;
            x=inputs.Set(n,0);
            if(capture)p.CaptureParameter(inputs,n,x);
            if(v.world==null && n.kind is not (K.Scatter or K.Fan or K.Circle or K.Converge))
            {
                for(int port=1;port<n.links.Length;port++)
                {
                    var source=graph.Dependency(n.links[port]);
                    if(source==null || !Depends(source,new()))continue;
                    p.TrackInput(n,port);
                    if(list.Count>1 && randomBranches && v.PerBranch(source))p.variesByBranch=true;
                }
            }
            switch(n.kind)
            {
                case K.Power:p.power*=x;p.damage*=x;break;
                case K.Penetration:p.power*=x;break;
                case K.Damage:p.damage*=x;p.tissueMultiplier*=x;break;
                case K.Speed:p.speed*=x;break;
                case K.Mass:p.volumeScale*=x;break;
                case K.Gravity:p.gravity=x;break;
                case K.Size:p.size*=x;break;
                case K.Volume:p.volumeScale*=x*.01f;break;
                case K.Radius:p.radius=x*.01f;break;
                case K.Kick:p.kick=x*.01f;break;
                case K.Durability:p.durability=x;break;
                case K.Elasticity:p.elasticity=x*.01f;break;
                case K.Stabilize:p.stable=1-x*.01f;break;
                case K.Coating:p.coating=x*.01f;break;
                case K.Frequency:p.frequency=x*.01f;break;
                case K.Duration:p.duration=x*.01f;break;
                case K.Sine:case K.Spiral:
                    p.sine=x;p.spiral=n.kind==K.Spiral;p.hz=inputs.Set(n,1)*2*Mathf.PI*(n.values[4]==0?1:-1);
                    p.phase=inputs.Set(n,2)*Mathf.Deg2Rad;p.plane=inputs.Set(n,3);break;
                case K.Scatter:case K.Fan:case K.Circle:case K.Converge:
                    p.Pattern(n,inputs,i,list.Count,inputs.Shape(n,2));break;
                case K.Seek:case K.Return:
                    p.seek=n;p.goal=inputs.Vector(n,1);p.returnAt=n.kind==K.Return?x:0;
                    p.turn=n.kind==K.Return?inputs.Set(n,1):x;p.once=n.kind==K.Seek && n.interval==1;break;
                case K.Bounce:case K.Through:
                    p.bounces=n.kind==K.Bounce?x:0;p.through=n.kind==K.Through?x:0;p.loss=inputs.Set(n,1)*.01f;break;
                case K.Trail:p.trails.Add(new Trail{id=inputs.Matter(n,1),amount=x,gap=v.world==null && v.Variable(n,1)?1:inputs.Set(n,1),shift=inputs.Set(n,2),shape=inputs.Shape(n,2)});break;
            }
        }
        foreach(var p in list)p.CheckPower(n);
        if(n.kind!=K.Split && sharedGroups!=null && sharedGroups.Contains(wire))
            cache[wire]=list.ConvertAll(p=>p.CopyLane());
        if(v.world==null && list.Count>0)stages[n.id]=(list.Count,list[0].power,list[0].volumeScale);
        return list;
    }
    internal List<BarrelProgram> Volley(Node n,GunValues v)
    {
        if(v.world!=null && baked.TryGetValue(n.id,out var ready))return ready;
        var list=Group(v,n.links[2],new());
        if(list.Count==0)throw new InvalidOperationException("Выстрелить · группа пуста");
        var shape=v.Shape(n,1);
        var watchers=new List<Node>(graph.Watchers(n)).ToArray();
        var scaled=new Dictionary<int,GraphShape>{{1,shape}};
        // Профиль дроби определяется связями учебного ТОЗ. Одноклеточный шар
        // делится до разброса. Произвольные фигуры и «Умножение» не сужаем.
        var scatter=graph.Input(n,2);
        var split=scatter?.kind==K.Scatter?graph.Input(scatter,0):null;
        bool pellets=split?.kind==K.Divide && split.links[0]==0 && graph.Input(n,1)?.kind==K.Ball;
        Lane[] pellet=null;
        float prior=0;
        foreach(var p in list)
        {
            var inputs=p.values??v;
            var basis=inputs.Shape(n,1);
            GraphShape s;
            if(basis!=shape)s=basis.Scaled(p.size,p.size,p.size);
            else if(!scaled.TryGetValue(p.size,out s))scaled[p.size]=s=shape.Scaled(p.size,p.size,p.size);
            p.branch=p.values?.frame.branch??0;
            p.values=null;
            p.priorVolume=prior;prior+=p.volumeScale;
            p.basis=basis;p.launchedShape=s;
            p.lanes=s.lanes;p.sphere=s.sphere;p.roll=s.roll;
            p.material=inputs.Matter(n,3);p.fire=n;p.contact=graph.Next(n.id);p.observers=watchers;
            p.sine*=p.stable;p.spread*=p.stable;
            if(p.stable!=1){p.bearing=Vector3.Slerp(Vector3.forward,p.bearing,p.stable);p.offset*=p.stable;}
            if(p.bounces>0)p.bounces+=p.durability;
            if(p.through>0)p.through+=p.durability;
            var sections=new HashSet<int>();
            int cells=0;
            foreach(var l in p.lanes)
            {
                cells+=Mathf.RoundToInt(l.size.z);
                if(l.section<0 || sections.Add(l.section))p.area++;
            }
            // Геометрия уже масштабирована. Доля группы учитывается ровно один раз.
            if(p.material==0)throw new InvalidOperationException(n.Def.name+" · выберите вещество");
            p.volume=cells*p.volumeScale;
            p.mass=materials.density[p.material]*p.volume;
            if(pellets && p.sphere && p.volumeScale<1)
            {
                // Shape для событий и стоимость относятся к исходной клетке.
                // Массу уже поделили в Portion. Рендер, мир и тело используют
                // один диаметр. Сохраняем полную работу доли при меньшем сечении.
                float diameter=Mathf.Pow(p.volumeScale,1f/3);
                p.lanes=pellet??=new[]{new Lane(0,0,diameter,diameter)};
                p.tissueMultiplier/=diameter*diameter;
            }
        }
        return list;
    }

    bool Depends(Node n,HashSet<int> seen)
    {
        if(n==null || !seen.Add(n.id))return false;
        if(n.Step || n.Watches || n.kind is K.Trigger or K.Scan or K.FromPrint or K.Sample or K.Count or K.FindTarget or K.Surface
            or K.Recall or K.Probe or K.TestPoint or K.Random or K.Move or K.Direction or K.Match or K.Seek or K.Return)return true;
        foreach(int link in n.links)if(Depends(graph.Dependency(link),seen))return true;
        return false;
    }
    // Датчик и память выбирают вещество в момент запуска. Для цены ствола
    // учитываем наибольшую плотность, которую может вернуть этот вход.
    (float min,float max) DensityBounds(Node source)
    {
        float min=float.PositiveInfinity,max=0;
        var seen=new HashSet<int>();
        void Include(byte id)
        {
            float density=materials.density[id];
            min=Mathf.Min(min,density);
            max=Mathf.Max(max,density);
        }
        void Visit(Node n)
        {
            if(!seen.Add(n.id))return;
            if(n.kind>=K.Water)Include(materials.ids[n.kind]);
            else if(n.kind==K.BySample)
            {
                // Запасное вещество тоже входит в число установленных.
                foreach(byte id in installed)Include(id);
            }
            else if(n.kind==K.ChooseMatter)
            {
                Visit(graph.Input(n,1));
                Visit(graph.Input(n,2));
            }
        }
        Visit(source);
        return (min,max);
    }
    void Build()
    {
        var trigger=graph.nodes.Find(n=>n.kind==K.Trigger);
        root=graph.Next(trigger.id);
        var v=new GunValues(new GunFrame{plan=this,axis=Vector3.forward});
        var groups=new HashSet<int>();
        foreach(var dest in graph.nodes)
        foreach(int link in dest.links)
        {
            if(link==0)continue;
            var src=graph.Find(link);
            if(src.Output(link)==GunGraph.Port.Options && !groups.Add(link))(sharedGroups??=new()).Add(link);
            if(src.Parameter(link) && v.Variable(src,0))(sampled??=new()).Add(src.id);
        }
        if(root.kind==K.Queue && !v.Variable(root,0) && !v.Variable(root,1) && graph.Next(root.id)?.Fires==true)
        {
            queue=root;ticks=v.Set(root,0);interval=v.Set(root,1)*.01f;
        }
        int work=0,shots=0,sections=0;
        var checkedInputs=new HashSet<int>();
        void CheckInputs(Node n)
        {
            if(!checkedInputs.Add(n.id))return;
            for(int i=0;i<n.links.Length;i++)
            {
                var src=graph.Dependency(n.links[i]);
                if(src==null || src.Step || src.Watches || src.kind==K.Trigger)continue;
                CheckInputs(src);
                if(n.Def.inputs[i]!=GunGraph.Port.Shape)continue;
                var shape=v.Shape(n,i);
                if(!Depends(src,new()))
                {
                    if(shape.lanes.Length==0)throw new InvalidOperationException(n.Def.name+" · пустая форма");
                    (constantShapes??=new())[src.id]=shape;
                }
            }
        }
        float directCost=0;
        // У пассивного пути (наблюдение, память) к стоимости команд добавится
        // стандартный удар. Выбор сравнивает два полных сценария касания.
        var passive=new Dictionary<int,float>();
        float Passive(Node n)=>n==null?0:passive[n.id];
        float Visit(Node n,BarrelProgram source,int calls,float time)
        {
            if(n==null)return 0;
            float cost=Quote(n,source,calls,time);
            Node Next(int i=0)=>graph.Next(n.Wire(i));
            passive[n.id]=n.kind switch
            {
                K.If or K.Alternate=>Mathf.Max(Passive(Next()),Passive(Next(1))),
                K.Both=>Passive(Next())+Passive(Next(1)),
                K.Sequence when !Replaces(Next(1))=>Passive(Next())+Passive(Next(1)),
                K.Print or K.StoreShape or K.Remember or K.Counter or K.Contact=>.02f+Passive(Next()),
                _=>Replaces(n)?float.NegativeInfinity:cost
            };
            return cost;
        }
        float Quote(Node n,BarrelProgram source,int calls,float time)
        {
            CheckInputs(n);
            if((work+=calls)>1024)throw new InvalidOperationException(n.Def.name+" · больше 1024 событий за спуск");
            Node Next(int i=0)=>graph.Next(n.Wire(i));
            int x=v.Set(n,0);
            if(n.kind==K.StoreShape && constantShapes!=null &&
                constantShapes.TryGetValue(graph.Input(n,1).id,out var stored))constantShapes[n.id]=stored;
            if(n.Fires)
            {
                bool dynamic=false;
                for(int i=1;i<n.links.Length;i++)dynamic|=Depends(graph.Dependency(n.links[i]),new());
                var group=Volley(n,v);
                if(!dynamic)
                {
                    baked[n.id]=group;
                    // При одинаковом размере все траектории делят одну фигуру.
                    // Через событие её объём и сечение остаются известными.
                    var actual=group[0].Shape;
                    if(group.TrueForAll(p=>p.Shape==actual))
                    {
                        (constantShapes??=new())[n.id]=actual;
                        foreach(var watch in group[0].observers)constantShapes[watch.id]=actual;
                    }
                }
                variable|=dynamic;
                series=Mathf.Max(series,time);
                if((shots+=calls*group.Count)>128)throw new InvalidOperationException("Предел спуска · 128 снарядов");
                if(first==null)
                {
                    first=group;var a=group[0];fire=n;contact=a.contact;count=group.Count;mass=a.mass;volume=a.volume;volumeScale=a.volumeScale;power=a.power;
                    speed=a.speed;spread=a.spread;trails=a.trails;lanes=a.lanes;sphere=a.sphere;roll=a.roll;material=a.material;
                    usesPrint=graph.Input(n,1).kind==K.FromPrint && graph.Input(n,1).value==0 && graph.Input(n,1).interval==0;
                }
                float total=0;
                var substance=graph.Input(n,3);
                bool variableMatter=substance.kind<K.Water && Depends(substance,new());
                var densities=variableMatter?DensityBounds(substance):default;
                bool canBounce=false;
                foreach(var p in group)
                {
                    lowPower=Mathf.Min(lowPower,p.power);highPower=Mathf.Max(highPower,p.power);
                    float maxMass=variableMatter?densities.max*p.volume:p.mass;
                    lowMass=Mathf.Min(lowMass,variableMatter?densities.min*p.volume:p.mass);
                    highMass=Mathf.Max(highMass,maxMass);
                    int reserve=p.lanes.Length;
                    var shape=graph.Input(n,1);
                    if(shape.kind==K.FromPrint && shape.value==0)reserve=Math.Max(reserve,25*p.size*p.size);
                    else if(shape.kind==K.Scan)
                    {
                        int radius=v.Set(shape,0),side=2*radius+1;
                        reserve=Math.Min(256,side*side*(radius+1)*p.size*p.size);
                    }
                    else if(constantShapes?.ContainsKey(shape.id)!=true && Depends(shape,new()) &&
                        shape.kind is not (K.Ball or K.Hemisphere or K.Cube or K.Block or K.Disc or K.Cylinder or K.Cross))reserve=256;
                    if(reserve>256)throw new InvalidOperationException("Форма · предел 256 участков сечения");
                    if(reserve==0)throw new InvalidOperationException("Форма пуста");
                    if((sections+=calls*reserve)>2048)throw new InvalidOperationException("Предел спуска · 2048 участков сечения");
                    if(reserve>p.lanes.Length)p.area=Mathf.Max(p.area,reserve);
                    area=Mathf.Max(area,p.area);
                    canBounce|=p.bounces>0;
                    int contacts=1+p.bounces+p.through;
                    // При совместном усилении «Силой» цена остаётся 0,09 за базовую пару.
                    float cost=.045f+.05f*p.power/32+.015f*maxMass+.04f*p.damage/100+.005f*p.speed/160;
                    cost+=.04f*p.volumeScale*p.coating;
                    foreach(var t in p.trails)cost+=t.amount*.07f*p.frequency*p.coating/t.gap;
                    float prior=directCost;
                    directCost=.13f*p.area*p.power/32;
                    float action=Visit(p.contact,p,calls*contacts,time);
                    float observed=Passive(p.contact);
                    foreach(var obs in p.observers)
                    {
                        if(obs.kind==K.Contact)
                        {
                            action+=Visit(obs,p,calls*contacts,time);
                            observed+=Passive(obs);
                            continue;
                        }
                        int repeat=obs.kind switch {K.Distance=>v.Set(obs,1),K.Rebound=>p.bounces,_=>1};
                        if(repeat>0)cost+=repeat*Visit(obs,p,calls*repeat,time);
                    }
                    if(!float.IsNegativeInfinity(observed))
                    {
                        action=Mathf.Max(action,observed+directCost);
                        if((work+=calls*contacts)>1024)throw new InvalidOperationException("Прямой удар · больше 1024 событий за спуск");
                        ContactPower=Mathf.Max(ContactPower,p.power);
                    }
                    cost+=action*contacts;
                    directCost=prior;
                    total+=cost;
                }
                if(!canBounce && Array.Exists(group[0].observers,o=>o.kind==K.Rebound))
                    throw new InvalidOperationException("Отскок · нужен рикошет в этой группе");
                return total<=1?total:Mathf.Sqrt(total);
            }
            if(n.kind==K.Queue)
            {
                variable|=v.Variable(n,0);
                time+=(x-1)*v.Set(n,1)*.01f;
                return x*Visit(Next(),source,calls*x,time)+Visit(Next(2),source,calls,time);
            }
            if(n.Pair)
            {
                var before=(work,shots,sections);
                float a=Visit(Next(),source,calls,time);
                bool exclusive=n.kind is K.If or K.Alternate;
                var after=(work,shots,sections);
                if(exclusive)(work,shots,sections)=before;
                float b=Visit(Next(1),source,calls,time+(n.kind==K.Sequence?x*.01f:0));
                if(!exclusive)return a+b;
                work=Math.Max(after.work,work);shots=Math.Max(after.shots,shots);sections=Math.Max(after.sections,sections);
                variable=true;
                return Mathf.Max(a,b);
            }
            float own=.02f;
            if(n.kind==K.Blast)
            {
                float strength=source.power*v.Set(n,1)*.01f;
                ContactPower=Mathf.Max(ContactPower,strength);
                float r=x*source.radius;
                own=.12f*(n.links[1]==0?r*r*r:ShapeCost(n,1)/4f)/16*strength/64;
            }
            else if(n.kind==K.Compress)
            {
                float r=CompressionSize(x,source.radius);
                int ball=Mathf.CeilToInt(4.2f*r*r*r);
                int area=n.links[1]==0?8*ball:ShapeCost(n,1);
                int form=n.links[4]==0?ball:ShapeCost(n,4);
                // Один запуск собирает сетку, пересоздаёт коллайдеры и карту тел.
                work+=calls*(32+area/128+form/16);
                own=.2f+area*.0002f+form*.001f;
            }
            else if(n.kind==K.GuideBody)
            {
                float wait=x/12f+v.Set(n,1)*.01f;
                time+=wait;
                work+=calls*64;
                own=.35f+.1f*wait+.004f*v.Set(n,3);
            }
            else if(n.kind==K.Emit)own=.04f*x*source.volumeScale;
            else if(n.kind==K.Replace)own=.02f*x;
            else if(n.kind==K.Grow)
            {
                own=.04f*v.Set(n,4);time+=v.Set(n,1)*x*.01f;
                work+=calls*x;
            }
            else if(n.kind is K.Push or K.Pull or K.Vortex or K.Front)
            {
                bool speedFromEvent=n.kind==K.Front && v.Variable(n,3);
                float duration=n.kind==K.Front?x*source.radius/(speedFromEvent?1:v.Set(n,3)):v.Set(n,3)*.01f;
                time+=duration*source.duration;own=.04f*x*source.radius*(1+duration*source.duration)*source.kick*v.Set(n,1)*.01f;
            }
            else if(n.kind==K.Delay)time+=x*.01f;
            else if(n.kind==K.Direct){own=directCost;ContactPower=Mathf.Max(ContactPower,source.power);}
            return own+Visit(Next(),source,calls,time);
        }
        int ShapeCost(Node n,int i)=>constantShapes!=null &&
            constantShapes.TryGetValue(graph.Input(n,i).id,out var known)?known.Volume:4096;
        seconds=.35f+Visit(root,new BarrelProgram(graph,materials),1,0);
        if(work>1024)throw new InvalidOperationException("Больше 1024 событий за спуск");
        if(first==null)count=0;
        maxShots=shots;
    }
    internal static float CompressionSize(int radius,float scale)=>Mathf.Clamp(radius*scale,1,6);
    internal int maxShots;
    internal bool Replaces(Node n)
    {
        if(n==null)return false;
        if(n.kind==K.Queue && Replaces(graph.Next(n.Wire(2))))return true;
        if(n.kind is K.Direct or K.Blast or K.Emit or K.Replace or K.Push or K.Pull or K.Vortex or K.Front or K.Grow or K.Compress or K.GuideBody)return true;
        return !n.Fires && (Replaces(graph.Next(n.id)) || n.Pair && Replaces(graph.Next(-n.id)));
    }
}
