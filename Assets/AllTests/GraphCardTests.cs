using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;

// Программы песочницы. Проверяем результат обработки карты в стволе,
// а для событий и действий — изменения в отдельном мире и памяти оружия.
internal sealed class GraphCardTests
{
    readonly NodeWeapon gun;
    readonly VoxelWorld world=new(64,32,32);
    readonly CellOperations ops;
    readonly FreeParticles fp;
    readonly Projectiles shots;
    readonly Vector3 origin=new(12.5f,16.5f,16.5f);
    Vector3 Aim=>origin+Vector3.right*8;
    int At(int x,int y=16)=>world.Idx(x,y,16);

    GraphCardTests(MaterialLibrary lib,MaterialRegistry reg)
    {
        var source=new NodeWeapon(lib,reg);
        gun=source.OpenSandbox(i=>source.barrels[i].graph);
        ops=new CellOperations(world){previewOnly=true};
        ops.SetKinds(reg.kind);
        fp=new FreeParticles(world,ops,reg,128);
        fp.SetLibrary(lib);
        shots=new Projectiles(world,reg,fp,ops,lib);
    }

    internal static void Run(MaterialLibrary lib,MaterialRegistry reg)
    {
        var t=new GraphCardTests(lib,reg);
        try
        {
            t.ProjectileMass(reg);
            t.Shapes();
            t.Groups();
            t.Numbers();
            t.Sensors();
            t.Fields();
            t.Contacts();
            t.Sequence();
        }
        finally{t.shots.Dispose();t.fp.Dispose();}
    }

    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Карты РО · "+message);
    }
    static Node Add(GunGraph g,K kind,params int[] links)
    {
        var n=g.Add(kind,0,0);
        links.CopyTo(n.links,0);
        return n;
    }
    BarrelProgram Compile(GunGraph g)
    {
        var error=BarrelProgram.Compile(g,gun.materials,out var plan);
        Check(error==null,error);
        return plan;
    }
    void Launch(GunGraph g)=>shots.LaunchGraph(gun,Compile(g),origin,Aim);

    void ProjectileMass(MaterialRegistry reg)
    {
        var g=GunGraph.Basic(K.Ball,false);
        var fire=g.Find(2);
        var size=Add(g,K.Size);
        size.value=2;
        fire.links[2]=size.id;
        var sand=Compile(g);
        Check(sand.volume==8 && sand.mass==8*reg.dens[gun.ids[K.Sand]],"масса шара при удвоении размера");
        fire.links[3]=Add(g,K.Wood).id;
        var wood=Compile(g);
        var round=shots.LaunchGraph(gun,wood,origin,Aim);
        Check(wood.mass==8*reg.dens[gun.ids[K.Wood]] && round.volume==8 && round.mass==wood.mass &&
            round.coatingVolume==1 && round.materialId==gun.ids[K.Wood],"вещество, объём и масса в прогнозе и полёте");
        shots.Clear();
        var empty=g.Copy();
        empty.Find(2).links[3]=0;
        var saved=WeaponBlueprint.Capture("Без вещества",0,gun,_=>empty);
        var draft=saved.Restore(gun)[0];
        Check(draft.program==null && draft.graph.Find(2).links[3]==0,"незавершённый чертёж доступен только для редактирования");
        var divide=Add(g,K.Divide,size.id);
        divide.value=4;
        fire.links[2]=Add(g,K.Fuse,divide.id).id;
        Check(Compile(g).mass==wood.mass,"слияние долей восстанавливает массу");
    }

    void Shapes()
    {
        GraphShape Shape(K kind)=>Compile(GunGraph.Basic(kind,false)).Shape;
        var wave=Shape(K.Wave);
        Check(wave.Volume==11 && wave.Contains(new Vector3(2,2,0)) && !wave.Contains(Vector3.right*2),"изгиб волны");
        var half=Shape(K.Hemisphere);
        Check(half.Contains(Vector3.forward*3) && half.Contains(Vector3.up*3) && !half.Contains(Vector3.back),"срез полусферы");
        var block=Shape(K.Block);
        Check(block.Volume==24 && block.lanes.Length==12 && block.Contains(new Vector3(1,1.5f,.5f)),"блок 3×4×2");
        var torus=Shape(K.Torus);
        Check(torus.Contains(new Vector3(4,0,1)) && !torus.Contains(Vector3.zero),"трубка и просвет тора");
        Check(Shape(K.Cylinder).Volume==65 && Shape(K.Disc).Volume==29,"пять сечений цилиндра и плоский диск");
        var cone=Shape(K.Cone);
        Check(cone.Contains(new Vector3(3,0,-2.5f)) && cone.Contains(Vector3.forward*2.5f) &&
            !cone.Contains(new Vector3(1,0,2.5f)),"сужение конуса");
        var branch=Shape(K.Branch);
        Check(branch.Contains(Vector3.down*3) && branch.Contains(new Vector3(-2,2,0)) &&
            branch.Contains(new Vector3(2,2,0)),"ствол и обе ветви");

        var g=GunGraph.Basic(K.Cube,false);
        g.Find(3).value=3;
        var cross=Add(g,K.Cross);
        GraphShape Combine(K kind,params int[] inputs)
        {
            g.Find(2).links[1]=Add(g,kind,inputs).id;
            return Compile(g).Shape;
        }
        var shell=Combine(K.Hollow,3);
        Check(shell.Volume==26 && !shell.Contains(Vector3.zero),"оболочка куба");
        Check(Combine(K.Union,3,cross.id).Volume==31,"объединение без повторного счёта");
        Check(Combine(K.Intersect,3,cross.id).Volume==5,"пересечение куба и креста");
    }

    void Groups()
    {
        List<BarrelProgram> Group(params K[] kinds)
        {
            var g=GunGraph.Basic(K.Ball,false);
            int previous=0;
            foreach(var kind in kinds)
            {
                var n=Add(g,kind,previous);
                if(kind==K.Gravity)n.value=-17;
                if(kind is K.Penetration or K.Damage)n.value=3;
                if(kind==K.Seek){n.links[1]=g.Find(1).Wire(3);n.interval=1;}
                if(kind==K.Divide)n.value=3;
                previous=n.id;
            }
            g.Find(2).links[2]=previous;
            var plan=Compile(g);
            var values=new GunValues(new GunFrame{plan=plan,point=origin,aim=Aim,axis=Vector3.right},shots);
            return plan.Volley(plan.fire,values);
        }
        var p=Group(K.Mass,K.Gravity,K.Volume,K.Kick,K.Coating,K.Frequency,K.Duration)[0];
        Check(p.mass==gun.materials.density[p.material]*4 && p.gravity==-17 && p.volume==4 && p.kick==1.5f && p.coating==1.5f &&
            p.frequency==1.5f && p.duration==1.5f,"масса, тяжесть, доза, толчок, покрытие, частота и срок");
        var pierce=Group(K.Penetration)[0];
        var damage=Group(K.Damage)[0];
        Check(pierce.power==96 && pierce.damage==100 && damage.power==32 && damage.damage==300 &&
            damage.tissueMultiplier==3,"раздельные множители пробития и урона");
        var sine=Group(K.Sine,K.Stabilize)[0];
        var spiral=Group(K.Spiral)[0];
        Check(!sine.spiral && sine.sine==.5f && spiral.spiral && spiral.sine==1,"подавление колебаний и спираль");
        var scatter=Group(K.Divide,K.Scatter);
        Check(scatter.Count==3 && scatter[0].bearing==Vector3.forward && scatter[1].bearing.x>0 &&
            scatter[1].bearing.x==-scatter[2].bearing.x,"разброс симметричной пары");
        var circle=Group(K.Divide,K.Circle);
        var sum=circle[0].bearing+circle[1].bearing+circle[2].bearing;
        Check(circle[0].bearing.x>0 && circle[1].bearing.y>0 && circle[2].bearing.y<0 &&
            sum.normalized==Vector3.forward,"три разных направления на кольце");
        foreach(var lane in Group(K.Divide,K.Converge))
            Check(lane.offset.sqrMagnitude>0 && Vector3.Dot(lane.offset,lane.bearing)<0 &&
                lane.bearing==(Vector3.forward*16-lane.offset).normalized,"сведение к общей точке");
        var seek=Group(K.Seek)[0];
        var back=Group(K.Return)[0];
        Check(seek.once && seek.goal==Aim && seek.returnAt==0 && back.returnAt==25 && !back.once,"наведение и начало возврата");
        var bounce=Group(K.Bounce,K.Durability,K.Elasticity)[0];
        Check(bounce.bounces==3 && bounce.through==0 && Mathf.Approximately(bounce.elasticity,.9f),"запас и упругость рикошета");
    }

    void Numbers()
    {
        var g=new GunGraph();
        var start=Add(g,K.Trigger);
        var a=Add(g,K.Number);a.value=20;
        var b=Add(g,K.Number);b.value=30;
        var sum=Add(g,K.Add,a.id,b.id);
        var map=Add(g,K.Remap,sum.id);
        map.values[2]=-10;map.values[3]=30;
        var compare=Add(g,K.Compare,a.id,b.id);compare.value=3;
        var opposite=Add(g,K.Not,compare.id);
        var both=Add(g,K.And,compare.id,opposite.id);
        var any=Add(g,K.Or,compare.id,opposite.id);
        var random=Add(g,K.Random,b.id,a.id);random.value=1;
        var choice=Add(g,K.If,start.id,any.id);
        var store=Add(g,K.Remember,choice.id,map.id);
        var sink=Add(g,K.Remember,choice.Wire(1),random.id);
        var plan=Compile(g);
        GunValues Read(int branch)=>new(new GunFrame{plan=plan,run=new GunRun{seed=777},branch=branch},shots);
        var v=Read(1);
        Check(v.Num(store,1)==10,"сумма и середина пересчитанного диапазона");
        Check(v.Test(opposite,0) && !v.Test(both,1) && v.Test(choice,1),"сравнение, отрицание и ИЛИ");
        float pick=v.Num(sink,1);
        Check(pick>=20 && pick<=30 && pick==Mathf.Round(pick) && pick==Read(2).Num(sink,1),"целое случайное на весь спуск");
        choice.links[1]=both.id;
        b.value=100;
        plan=Compile(g);
        Check(!Read(1).Test(choice,1),"ложный второй вход И");
        Check(Read(1).Num(store,1)==30,"ограничение диапазона сверху");
        map.values[4]=1;
        plan=Compile(g);
        Check(Mathf.Approximately(Read(1).Num(store,1),38),"продолжение диапазона за верхней границей");
    }

    void Sensors()
    {
        var g=GunGraph.Basic(K.Ball,false);
        var terrain=Add(g,K.Target);
        var find=Add(g,K.FindTarget,0,0,terrain.id);find.value=8;
        var point=Add(g,K.TestPoint,terrain.id,find.id);
        var sample=Add(g,K.Sample,find.id);
        var sand=Add(g,K.Sand);
        var match=Add(g,K.Match,sand.id,sample.id);
        var copy=Add(g,K.BySample,sample.id,Add(g,K.Ice).id);
        var condition=Add(g,K.And,point.id,match.id);
        g.Find(2).links[3]=copy.id;
        var plan=Compile(g);
        GunValues Read()=>new(new GunFrame{plan=plan,point=origin,axis=Vector3.right,aim=Aim},shots);
        Check(!Read().Read(find).found,"без рельефа поиск пуст");
        ops.Create(At(18),gun.ids[K.Wood]);
        ops.Create(At(15),gun.ids[K.Sand]);
        var v=Read();
        Check(v.Read(find).count==3 && v.Vector(point,1)==origin+Vector3.right*3 && v.Read(sample).found,
            "ближайшая занятая клетка и проба");
        Check(v.Test(condition,0) && v.Test(condition,1) && v.Matter(plan.fire,3)==gun.ids[K.Sand],
            "точка на рельефе и копия установленного вещества");
        Check(plan.Volley(plan.fire,v)[0].mass==gun.materials.density[gun.ids[K.Sand]],"масса по пробе");
        ops.Clear(At(15));
        v=Read();
        Check(!v.Test(condition,1) && v.Read(sample).sample==gun.ids[K.Wood] &&
            v.Matter(plan.fire,3)==gun.ids[K.Ice],"запасная карта при недоступном образце");
        Check(plan.Volley(plan.fire,v)[0].mass==gun.materials.density[gun.ids[K.Ice]],"масса запасного вещества");
        ops.Clear(At(18));
    }

    void Fields()
    {
        foreach(var kind in new[]{K.Pull,K.Vortex,K.Front})
        {
            fp.Clear();
            Check(fp.TryAddTrail(origin+Vector3.up*2,gun.ids[K.Water]),"частица в зоне поля");
            var g=new GunGraph();
            var trigger=Add(g,K.Trigger);
            Add(g,kind,trigger.id);
            Launch(g);
            var speed=fp.Velocity(0);
            if(kind==K.Pull)Check(speed.y<0 && speed.z==0,"притяжение к центру");
            if(kind==K.Vortex)Check(speed.y<0 && speed.z>0,"вихрь втягивает и вращает");
            if(kind==K.Front)
            {
                shots.Step(.05f);
                Check(fp.Velocity(0)==Vector3.zero,"волна ещё не дошла");
                for(int i=0;i<3;i++)shots.Step(.05f);
                var impulse=fp.Velocity(0);
                for(int i=0;i<6;i++)shots.Step(.05f);
                Check(impulse.y>0 && fp.Velocity(0)==impulse,"один импульс за проход волны");
            }
        }
        fp.Clear();
    }

    void Contacts()
    {
        // Рикошет уходит назад, сквозной полёт — ко второй стене впереди.
        foreach(var mode in new[]{K.Bounce,K.Through})
        {
            shots.Clear();
            gun.bank.numbers.Clear();
            int second=mode==K.Bounce?8:23;
            byte wood=gun.ids[K.Wood],ice=gun.ids[K.FrozenWater];
            ops.Create(At(17),wood);
            ops.Create(At(18,18),wood);
            ops.Create(At(second),wood);
            var g=GunGraph.Basic(K.Ball,false);
            var pass=Add(g,mode);pass.value=1;
            var fire=g.nodes.Find(n=>n.kind==K.Fire);
            fire.links[2]=pass.id;
            var contact=Add(g,K.Contact,fire.Wire(1));
            var surface=Add(g,K.Surface,Add(g,K.Cross).id);
            var filter=Add(g,K.Filter,Add(g,K.Wood).id);
            var change=Add(g,K.Replace,contact.id,Add(g,K.FrozenWater).id,filter.id,surface.id);
            var total=Add(g,K.Remember,change.id,change.Wire(1));total.values[2]=1;
            var stop=Add(g,K.Stop,fire.Wire(1));
            Add(g,K.Counter,stop.id).value=1;
            if(mode==K.Bounce)
            {
                var rebound=Add(g,K.Rebound,fire.Wire(1));
                Add(g,K.Remember,rebound.id,rebound.Wire(3)).value=2;
            }
            Launch(g);
            shots.Step(.035f);
            Check(world.g[At(17)]==ice && world.g[At(18,18)]==ice && gun.memory==2,
                mode+" · проекция на ступеньку и две замены");
            Check(gun.bank.numbers.TryGetValue(2,out var number)==(mode==K.Bounce) &&
                (mode!=K.Bounce || number==1),mode+" · номер отскока");
            for(int i=0;i<3;i++)shots.Step(.05f);
            Check(shots.GraphCount==0 && shots.GraphContacts==2 && world.g[At(second)]==ice &&
                gun.memory==3 && gun.bank.numbers.TryGetValue(1,out var stops) && stops==1,
                mode+" · второе касание и одна остановка");
            ops.Clear(At(17));ops.Clear(At(18,18));ops.Clear(At(second));
        }
    }

    void Sequence()
    {
        shots.Clear();
        fp.Clear();
        var g=new GunGraph();
        var trigger=Add(g,K.Trigger);
        var sequence=Add(g,K.Sequence,trigger.id);
        var cube=Add(g,K.Cube);cube.value=3;
        var sand=Add(g,K.WetSand);
        var fill=Add(g,K.Filling);fill.value=2;
        var first=Add(g,K.Emit,sequence.id,sand.id,fill.id,0,cube.id);first.value=1;
        var layers=Add(g,K.Layers,Add(g,K.BurningWood).id);layers.value=25;
        var next=Add(g,K.Emit,sequence.Wire(1),sand.id,layers.id,0,cube.id);next.value=4;
        var error=gun.Apply(0,g);
        Check(error==null,error);
        gun.launch=p=>shots.LaunchGraph(gun,p,origin,Aim);
        Check(gun.Pull() && !gun.Pull() && gun.Pending==1,"один спуск без повторного списания");
        gun.Step(.19f);
        Check(fp.count==1 && fp.Position(0).y==origin.y-1 && fp.GraphMaterial(0)==gun.ids[K.WetSand],
            "первая команда заполняет нижний слой сразу");
        gun.Step(.02f);
        gun.Step(1);
        int wet=0,wood=0;
        for(int i=0;i<fp.count;i++)
        {
            if(fp.GraphMaterial(i)==gun.ids[K.WetSand])wet++;
            if(fp.GraphMaterial(i)==gun.ids[K.BurningWood])wood++;
        }
        Check(fp.count==5 && wet==4 && wood==1,"вторая команда один раз делит четыре части в отношении 3 к 1");
    }
}
