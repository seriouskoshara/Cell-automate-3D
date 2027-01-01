using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using P=GunGraph.Port;

// Изменяемый черновик. Установки имеют устойчивый номер, координаты используются только редактором.
internal sealed partial class GunGraph
{
    internal enum Kind
    {
        Trigger,Fire,Ball,Cross,Cube,Ring,Wave,Rotate,Scale,Union,FromPrint,Subtract,
        Divide,Scatter,Multiply,Power,Speed,Mass,Sine,Trail,Queue,
        Direct,Blast,Emit,Both,If,Delay,Push,Print,Remember,
        Probe,Match,Number,Add,Recall,Greater,Filter,Fill,
        ChooseMatter,BySample,Replace,Launch,Grow,
        Hemisphere,Block,Torus,Cylinder,Disc,Cone,Branch,Shift,Hollow,Intersect,Surface,
        Filling,Layers,Gravity,Penetration,Damage,Size,Radius,Volume,Durability,Elasticity,
        Stabilize,Kick,Coating,Frequency,Duration,
        Spiral,Fan,Circle,Converge,Seek,Return,Bounce,Through,
        Pull,Vortex,Front,Sequence,Timer,Split,Join,Fuse,Alternate,
        Contact,Rebound,Distance,Stop,Compare,And,Or,Not,TestPoint,
        Target,Inside,Combine,Sample,FindTarget,Count,Scan,StoreShape,Counter,
        Arithmetic,Remap,Random,Direction,Move,Compress,GuideBody,
        Water,Dirt,Mud,Sand,WetSand,FireMatter,Steam,Ice,FrozenWater,Wood,BurningWood,Acid
    }
    internal enum Port { None,Signal,Shape,Options,Material,Test,Number,Filter,Distribution,Sample,Projectile,Point,Direction,Body }
    // У обычного числового провода по умолчанию замена. У оператора группы
    // второй выход может предложить другую операцию над ползунком получателя.
    internal enum Op : byte { Auto,Set,Add,Subtract,Multiply,Divide,Min,Max }
    internal const int LibraryStart=1024;
    internal sealed class Setting
    {
        internal string title;
        internal int min,max,start,input=-1;
        internal string[] choices;
        internal int Clamp(float value)=>Mathf.RoundToInt(Mathf.Clamp(value,min,max));
        internal string Text(int v)=>choices==null?v.ToString():choices[v];
    }
    internal sealed class Definition
    {
        internal readonly string name,hint;
        internal readonly int weight;
        internal int start=>settings.Count>0?settings[0].start:0;
        internal int min=>settings.Count>0?settings[0].min:0;
        internal int max=>settings.Count>0?settings[0].max:0;
        internal Port output=>outputs[0];
        internal Port[] inputs=Array.Empty<Port>(),outputs;
        internal string[] labels=Array.Empty<string>(),names;
        internal readonly List<Setting> settings=new();
        internal Op parameterOp;
        internal Definition Parameter(string label,Op op=Op.Set)
        {
            // У модификаторов группы второй выход публикует первый ползунок.
            parameterOp=op;
            return Out(P.Number,label);
        }
        int optional;
        internal bool Optional(int i)=>(optional&(1<<i))!=0;
        internal Definition(string name,string hint,int weight,Port output,string label=null)
        {
            this.name=name;this.hint=hint;this.weight=weight;
            outputs=new[]{output};names=new[]{label??PortName(output)};
        }
        internal Definition In(Port p,string label,bool opt=false)
        {
            int i=inputs.Length;
            if(opt)optional|=1<<i;
            Array.Resize(ref inputs,i+1);Array.Resize(ref labels,i+1);
            inputs[i]=p;labels[i]=label;
            return this;
        }
        internal Definition Out(Port p,string label)
        {
            int i=outputs.Length;
            Array.Resize(ref outputs,i+1);Array.Resize(ref names,i+1);
            outputs[i]=p;names[i]=label;
            return this;
        }
        internal Definition Set(string title,int start,int min,int max,string wire=null)
        {
            var setting=new Setting{title=title,start=start,min=min,max=max};
            settings.Add(setting);
            if(wire!=null)Bind(settings.Count-1,wire);
            return this;
        }
        // Добавляем новые входы в конец, чтобы не сдвигать уже существующие провода.
        internal Definition Bind(int index,string label)
        {
            settings[index].input=inputs.Length;
            return In(P.Number,label,true);
        }
        internal Definition Mode(string title,params string[] choices)
        {
            settings.Add(new Setting{title=title,max=choices.Length-1,choices=choices});
            return this;
        }
    }
    internal static readonly Dictionary<Kind,Definition> Catalog=new();
    static readonly Definition material=new("Вещество","Вещество из библиотеки мира.",1,P.Material);
    internal static Definition Schema(K kind)=>(int)kind>=LibraryStart?material:Catalog[kind];
    // Два первых выхода сохраняют кодировку прежних схем. Остальные содержат номер гнезда.
    const int Stride=1<<20;
    internal static int Socket(int wire)=>wire<0?1:wire/Stride;
    internal static int Source(int wire)=>wire<0?-wire:wire%Stride;
    // У сигнала есть один следующий шаг. Все данные допускают любое число читателей.
    internal static bool Shared(P p)=>p is not (P.None or P.Signal);
    internal sealed class Node
    {
        internal int id;
        internal K kind;
        internal Vector2 pos;
        internal int[] links,values;
        internal Op[] operations;
        internal Definition Def=>Schema(kind);
        internal int value {get=>values[0];set=>values[0]=value;}
        internal int interval {get=>values[1];set=>values[1]=value;}
        internal bool Fires=>kind is K.Fire or K.Launch;
        internal bool Watches=>Def.inputs.Length>0 && Def.inputs[0]==P.Projectile;
        internal bool Step=>Def.inputs.Length>0 && Def.inputs[0]==P.Signal;
        internal bool Pair=>kind is K.Both or K.If or K.Alternate or K.Sequence;
        internal int Wire(int index=0)=>index==1?-id:id+index*Stride;
        internal bool Parameter(int wire)=>Socket(wire)==1 && Def.parameterOp!=Op.Auto;
        internal void Link(int input,int wire)
        {
            if(links[input]!=wire)operations[input]=Op.Auto;
            links[input]=wire;
        }
        internal Op Operation(int input,Node source)
        {
            if(operations[input]!=Op.Auto)return operations[input];
            return source.Parameter(links[input])?source.Def.parameterOp:Op.Set;
        }
        internal Port Output(int wire)=>Socket(wire)<Def.outputs.Length?Def.outputs[Socket(wire)]:P.None;
        internal bool Optional(int i)=>Def.Optional(i);
        internal Node Copy()
        {
            var n=(Node)MemberwiseClone();
            n.links=(int[])links.Clone();n.values=(int[])values.Clone();
            n.operations=(Op[])operations.Clone();
            return n;
        }
    }
    internal readonly List<Node> nodes=new();
    // После первой раскладки редактор сохраняет расставленные игроком карты.
    internal bool arranged;
    int serial;
    internal Node Add(K k,float x,float y)
    {
        var d=Schema(k);
        var n=new Node { id=++serial,kind=k,values=new int[Math.Max(2,d.settings.Count)],pos=new Vector2(x,y),links=new int[d.inputs.Length] };
        n.operations=new Op[n.links.Length];
        for(int i=0;i<d.settings.Count;i++)n.values[i]=d.settings[i].start;
        nodes.Add(n);
        return n;
    }
    internal int Weight { get {int w=0;foreach(var n in nodes)w+=n.Def.weight;return w;} }
    internal Node Find(int id){foreach(var n in nodes)if(n.id==Source(id))return n;return null;}
    internal Node Next(int source)
    {
        foreach(var n in nodes)if(n.links.Length>0 && n.Def.inputs[0]==P.Signal && n.links[0]==source)return n;
        return null;
    }
    internal void Remove(Node n)
    {
        if(n==null || n.Def.weight==0)return;
        // Обходим только однозначную цепочку. События попадания и развилки
        // не эквивалентны входному сигналу, числовые выходы снимаются отдельно.
        var port=n.Def.output;
        int upstream=0;
        if(!n.Fires && !n.Pair && n.kind is not (K.Split or K.Join or K.GuideBody) &&
            n.links.Length>0 && n.Def.inputs[0]==port && Array.LastIndexOf(n.Def.inputs,port)==0 &&
            Source(n.links[0])!=n.id && Find(n.links[0])?.Output(n.links[0])==port)
            upstream=n.links[0];
        foreach(var other in nodes)for(int i=0;i<other.links.Length;i++)
            if(Source(other.links[i])==n.id)
                other.Link(i,other.links[i]==n.id && other.Def.inputs[i]==port && Source(upstream)!=other.id?upstream:0);
        nodes.Remove(n);
    }
    internal GunGraph Copy()
    {
        var g=new GunGraph{serial=serial,arranged=arranged};
        foreach(var n in nodes)g.nodes.Add(n.Copy());
        return g;
    }
    internal static GunGraph Basic(Kind shape=K.Ball,bool shotgun=true,Kind material=K.Sand)
    {
        var g=new GunGraph();
        var trigger=g.Add(K.Trigger,26,38);
        var fire=g.Add(K.Fire,437,68);
        fire.links[0]=trigger.id;
        fire.links[1]=g.Add(shape,213,122).id;
        if(shotgun)
        {
            var split=g.Add(K.Divide,26,266);
            var fan=g.Add(K.Scatter,221,266);
            fan.links[0]=split.id;
            fire.links[2]=fan.id;
        }
        fire.links[3]=g.Add(material,26,122).id;
        return g;
    }

    internal Node Input(Node n,int i)=>Find(n.links[i]);
    // Числовой выход читает только настройку. Для его вычисления не требуется
    // собирать группу, опрашивать её датчики или ждать события другой ветви.
    internal Node Dependency(int wire)
    {
        while(wire!=0)
        {
            var n=Find(wire);
            if(!n.Parameter(wire))return n;
            wire=n.links[n.Def.settings[0].input];
        }
        return null;
    }
    internal IEnumerable<Node> Watchers(Node fire)
    {
        foreach(var n in nodes)if(n.Watches && n.links[0]==fire.Wire(1))yield return n;
    }

    internal bool Launches(Node n)
    {
        if(n==null)return false;
        if(n.Fires)return true;
        for(int i=0;i<n.Def.outputs.Length;i++)
            if(n.Def.outputs[i]==P.Signal && Launches(Next(n.Wire(i))))return true;
        return false;
    }

    internal string Validate()
    {
        var used=new HashSet<int>();
        var depthById=new Dictionary<int,int>();
        var visiting=new HashSet<int>();
        string Visit(Node n)
        {
            if(depthById.ContainsKey(n.id))return null;
            if(visiting.Count>=64)return n.Def.name+" · глубина связей больше 64";
            if(!visiting.Add(n.id))return n.Def.name+" · замкнутая связь";
            var d=n.Def;
            int depth=1;
            for(int i=0;i<d.settings.Count;i++)
                if(n.values[i]<d.settings[i].min || n.values[i]>d.settings[i].max)return d.name+" · вне диапазона";
            for(int i=0;i<n.links.Length;i++)
            {
                int id=n.links[i];
                if(id==0)continue;
                Node src=Find(id);
                if(src==null || src.Output(id)!=d.inputs[i])return d.name+" · неверный вход «"+d.labels[i]+"»";
                if(!Shared(d.inputs[i]) && !used.Add(id))return src.Def.name+" · для двух действий используйте «Обе ветви»";
                var e=Visit(src);
                if(e!=null)return e;
                depth=Math.Max(depth,1+depthById[src.id]);
                if(depth>64)return d.name+" · глубина связей больше 64";
            }
            visiting.Remove(n.id);depthById[n.id]=depth;return null;
        }
        foreach(var n in nodes){var e=Visit(n);if(e!=null)return e;}
        var root=nodes.Find(n=>n.kind==K.Trigger);
        if(nodes.FindAll(n=>n.kind==K.Trigger).Count!=1)return "Нужен один спуск";
        if(nodes.FindAll(n=>n.kind==K.Fire).Count>1)return "Второй запуск требует ноду «Ещё выстрел»";
        if(root==null || Next(root.id)==null)return "Подключите действие к спуску";
        var scope=new HashSet<int>{root.id};
        string Inputs(Node n,bool hit,HashSet<int> seen)
        {
            if(!seen.Add(n.id))return null;
            if(n.kind==K.Counter && n.values[2]>n.values[3])return "Счётчик · начало больше предела";
            if(n.kind==K.Probe && !hit)return "Датчик касания · требуется касание";
            if(n.kind==K.Match && n.links[1]==0 && !hit)return "Проверить вещество · подключите пробу";
            if(n.kind==K.Filter && n.links[0]==0 && n.links[1]==0 && n.values[1]==0)
                return "По веществу · укажите вещество или пробу";
            if(n.kind==K.Surface && !hit)return "По поверхности · требуется касание";
            for(int i=0;i<n.links.Length;i++)
            {
                int wire=n.links[i];
                if(wire==0)
                {
                    if(!n.Optional(i))
                    {
                        string label=n.Def.labels[i],type=PortName(n.Def.inputs[i]);
                        return n.Def.name+" · подключите «"+label+"»"+(label==type?"":" ("+type+")");
                    }
                    continue;
                }
                if(n.Def.inputs[i] is P.Signal or P.Projectile)continue;
                var src=Dependency(wire);
                if(src==null)continue;
                if(src.Step || src.Watches || src.kind==K.Trigger)
                {
                    if(!scope.Contains(src.id))return n.Def.name+" · ещё нет данных «"+src.Def.name+"»";
                    continue;
                }
                var e=Inputs(src,hit,seen);
                if(e!=null)return e;
            }
            return null;
        }
        string Walk(Node n,bool hit,bool direct,int depth)
        {
            if(n==null)return null;
            if(depth>32)return n.Def.name+" · глубина действий больше 32";
            if(n.kind==K.Direct && !direct)return "Прямой удар · нужен текущий контакт";
            var e=Inputs(n,hit,new());
            if(e!=null)return e;
            scope.Add(n.id);
            if(n.Fires)
            {
                e=Walk(Next(n.id),true,true,depth+1);
                scope.Remove(n.id);
                foreach(var obs in Watchers(n))
                {
                    if(e!=null)return e;
                    e=Walk(obs,obs.kind==K.Contact,obs.kind==K.Contact,depth+1);
                }
                return e;
            }
            for(int i=0;i<n.Def.outputs.Length;i++)
            {
                if(n.Def.outputs[i]!=P.Signal)continue;
                var child=Next(n.Wire(i));
                if(child==null && (n.Pair || n.kind is K.Delay or K.Queue && i==0))return n.Def.name+" · подключите «"+n.Def.names[i]+"»";
                bool now=direct && n.kind is not (K.Delay or K.Queue or K.Direct or K.Grow or K.Push or K.Pull or K.Vortex or K.Front or K.GuideBody) && !(n.kind==K.Sequence && i==1);
                e=Walk(child,hit,now,depth+1);
                if(e!=null)return e;
            }
            scope.Remove(n.id);
            return null;
        }
        return Walk(Next(root.id),false,false,0);
    }
}
