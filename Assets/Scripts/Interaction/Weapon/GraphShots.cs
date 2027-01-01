using System;
using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;

public partial class Projectiles
{
    internal sealed class GraphShot
    {
        internal BarrelProgram plan;
        internal Action impact;
        internal List<(GunFrame frame,Node node)> completions;
        internal Vector3 position,velocity,side;
        internal Quaternion rotation;
        internal float[] energy;
        internal GunFrame frame;
        internal int bounces,through;
        internal float retained=1;
        internal int[] observations;
        internal (float period,int limit)[] periods;
        internal HashSet<PlayerController> passed;
        internal bool outside;
        internal Vector3 launch;
        internal float age,distance,farRange;
        internal byte substance;
        internal float mass;
        internal Color color;
        internal bool touched;
        // Одна и та же ячейка кольцевого буфера за время полёта может сменить колонку.
        internal readonly Dictionary<Vector3Int,float> visited=new();
        internal float Range=>farRange>0 ? farRange : 110;
        internal GunRound Round=>new GunRound { speed=plan.speed,gravity=plan.gravity,range=Range,power=plan.power*retained,coating=Mathf.Max(.0001f,plan.coating),impulse=Mathf.Max(.0001f,plan.kick),
            damage=1,baseImpact=plan.damage*retained,mass=this.mass,hasComputedMass=true,volume=plan.volume,coatingVolume=plan.volumeScale,materialId=substance,size=.5f };
    }
    readonly struct Crossing : IComparable<Crossing>
    {
        internal readonly int lane;
        internal readonly Vector3Int cell;
        internal readonly float t;
        internal readonly Vector3 normal,point;
        internal readonly bool actor;
        internal readonly byte sample;
        internal readonly (PlayerController body,float mass) target;
        internal Crossing(int lane,Vector3Int cell,float t,Vector3 normal,Vector3 point,bool actor=false,
            (PlayerController,float) target=default,byte sample=0)
        {this.lane=lane;this.cell=cell;this.t=t;this.normal=normal;this.point=point;this.actor=actor;this.target=target;this.sample=sample;}
        public int CompareTo(Crossing b)
        {
            int c=t.CompareTo(b.t);
            if(c==0)c=lane.CompareTo(b.lane);
            if(c==0)c=cell.y.CompareTo(b.cell.y);
            if(c==0)c=cell.z.CompareTo(b.cell.z);
            return c==0?cell.x.CompareTo(b.cell.x):c;
        }
    }
    readonly List<Crossing> crossings=new();
    readonly List<GraphShot> flying=new();
    readonly List<(float time,Action action)> waiting=new();
    internal int GraphCount=>flying.Count;
    internal int GraphContacts {get;private set;}
    internal int GraphBlasts {get;private set;}
    internal Vector3 LastGraphHit {get;private set;}
    GunRound lastLaunch;
    void ClearGraphs()
    {
        ClearGuidance();
        foreach(var field in fields)if(field.lockTrigger)field.values.frame.run.owner.ReleaseFire();
        flying.Clear();waiting.Clear();crossings.Clear();fields.Clear();graphTime=0;GraphBlasts=GraphContacts=0;
    }
    internal GunRound LaunchGraph(NodeWeapon weapon,BarrelProgram plan,Vector3 origin,Vector3 target)
    {
        var dir=(target-origin).normalized;
        if(dir.sqrMagnitude<.01f)dir=Vector3.forward;
        lastLaunch=default;
        var state=plan.run??new GunRun{owner=weapon,barrel=weapon.barrels[0],seed=weapon.fired,alternation=weapon.barrels[0].alternation};
        if(state.cycle==0){state.muzzle=origin;state.aim=target;}
        var f=new GunFrame{run=state,plan=plan,origin=origin,point=origin,axis=dir,aim=target,
            cell=Vector3Int.FloorToInt(origin),tick=plan.tick,cycle=++state.cycle,branch=++state.serial,light=Color.cyan};
        var start=plan.root;
        if(plan.queue!=null && plan.run!=null)
        {
            f.Record(start,plan.tick);
            Execute(f,plan.graph.Next(start.id));
            if(plan.tick==plan.ticks)Execute(f,plan.graph.Next(start.Wire(2)));
        }
        else Execute(f,start);
        return lastLaunch;
    }
    void SpawnGroup(GunFrame f,Node n,GunValues v)
    {
        var origin=v.Vector(n,5);
        var dir=v.Vector(n,4);
        if(dir.sqrMagnitude<.01f)dir=f.axis;
        origin=f.point+Vector3.ClampMagnitude(origin-f.point,110);
        if(!Loaded(Vector3Int.FloorToInt(origin),out _)){f.run.Report("Выстрелить · старт вне загруженного мира");return;}
        f.point=origin;f.axis=dir;f.orientation=default;
        if(!f.plan.baked.TryGetValue(n.id,out var group))
        {
            try{group=f.plan.Volley(n,new GunValues(f,this));}
            catch(InvalidOperationException ex){f.run.Report(ex.Message);return;}
        }
        GunRound round=default;
        var orientation=Quaternion.LookRotation(dir);
        foreach(var p in group)
        {
            if(p.lanes.Length==0){f.run.Report("Выстрелить · пустая форма при запуске");continue;}
            var axis=orientation*p.bearing;
            var start=origin+orientation*p.offset;
            if(p.once && (p.goal-start).sqrMagnitude>.001f)axis=(p.goal-start).normalized;
            var rot=Quaternion.LookRotation(axis)*Quaternion.AngleAxis(p.roll,Vector3.forward);
            var shot=new GraphShot{plan=p,position=start,launch=start,rotation=rot,farRange=FarRangeCells,
                side=Quaternion.AngleAxis(p.plane,axis)*(rot*Vector3.right),velocity=axis*p.speed,substance=p.material,
                mass=p.mass,color=library.materials[p.material].color,
                energy=new float[p.lanes.Length],observations=p.observers.Length==0?null:new int[p.observers.Length]};
            shot.frame=f;shot.frame.payload=p;shot.frame.projectile=shot;shot.frame.branch=p.branch!=0?p.branch:++f.run.serial;shot.frame.flight=true;shot.frame.retained=1;
            shot.frame.data=p.parameters??f.data;
            if(p.observers.Length>0)
            {
                shot.periods=new (float,int)[p.observers.Length];
                for(int j=0;j<p.observers.Length;j++)
                {
                    var observer=p.observers[j];
                    if(observer.kind is not (K.Timer or K.Distance))continue;
                    var values=new GunValues(shot.frame,this);
                    float period=values.Set(observer,0);
                    shot.periods[j]=observer.kind==K.Timer?(period*.01f,1):(period,values.Set(observer,1));
                }
            }
            shot.velocity.y+=.5f*p.gravity*Mathf.Min(shot.Range,(f.aim-origin).magnitude)/p.speed;
            Array.Fill(shot.energy,p.power);
            flying.Add(shot);round=shot.Round;
        }
        if(round.speed>0)
        {
            lastLaunch=round;
            MuzzleFlash(origin,dir,round,copies:group.Count);
            if(!f.flight)f.run.owner.discharged?.Invoke(origin,dir,round,group.Count);
        }
    }

    void Gather(GraphShot b,Vector3 step)
    {
        crossings.Clear();
        var lanes=b.plan.lanes;
        ShapeSweep sweep=default;
        Vector3 size=default;
        for(int i=0;i<lanes.Length;i++)
        {
            if(b.energy[i]<=0)continue;
            var lane=lanes[i];
            if(size!=lane.size){size=lane.size;sweep=new ShapeSweep(b.rotation,size,step);}
            var start=b.position+b.rotation*lane.offset;
            var end=start+step;
            var lo=Vector3Int.FloorToInt(Vector3.Min(start,end)-sweep.extent);
            var hi=Vector3Int.FloorToInt(Vector3.Max(start,end)+sweep.extent);
            if(hi.x<w.MinX || lo.x>=w.MaxX || hi.z<w.MinZ || lo.z>=w.MaxZ || hi.y<0 || lo.y>=w.sy)continue;
            for(int y=lo.y;y<=hi.y;y++)
            for(int z=lo.z;z<=hi.z;z++)
            for(int x=lo.x;x<=hi.x;x++)
            {
                if(!w.In(x,y,z))continue;
                int index=w.Idx(x,y,z);
                if(!w.chunkLoaded[w.ChunkOf(index)])continue;
                byte m=w.g[index];
                if(m==0 && !w.PaneAt(index) && !BodyManager.IsBodyCell(w,x,y,z))continue;
                var cell=new Vector3Int(x,y,z);
                var center=(Vector3)cell+Vector3.one*.5f;
                float t;Vector3 normal;
                if(!(b.plan.sphere?sweep.Sphere(center-start,out t,out normal):sweep.Intersect(center-start,out t,out normal)))continue;
                var point=Vector3.Max((Vector3)cell,Vector3.Min((Vector3)cell+Vector3.one,start+step*t));
                crossings.Add(new Crossing(i,cell,t,normal,point));
            }
            if(fp.combat==null)continue;
            var hit=fp.combat.FirstActor(start,step,size,b.rotation,b.plan.sphere,b.passed);
            if(hit.body!=null)crossings.Add(new Crossing(i,Vector3Int.FloorToInt(hit.point),hit.time,
                hit.normal,hit.point,true,(hit.body,hit.mass),hit.sample));
        }
        crossings.Sort();
    }

    bool ReactGraph(GraphShot b,int i,byte m)
    {
        if(m==0 || b.substance==0 || m==fp.hull || w.IsMixed(i) || float.IsInfinity(reg.strength[m]))return false;
        byte source=b.substance,target=m,state=w.state[i];
        if(!ShotContact.React(reg,ref target,ref source,w.mass[i],ref state,(uint)i+sequence++,true))return false;
        if(target!=m || state!=w.state[i]){ops.Transform(i,target);w.state[i]=state;w.TouchAwake(i);}
        if(source!=b.substance)
        {
            if(source!=0 && reg.kind[source] is MatKind.Gas or MatKind.Effect)
            {
                if(target==0)ops.Create(i,source);
                source=0;
            }
            b.substance=source;
            b.mass=reg.dens[source]*b.plan.volume;
            if(source!=0)b.color=library.materials[source].color;
        }
        return true;
    }


    GunFrame EventFrame(GraphShot b,Vector3 at)
    {
        var f=b.frame;
        f.point=f.center=at;f.axis=b.velocity.normalized;f.light=b.color;f.normal=-f.axis;
        f.retained=b.retained;f.orientation=b.rotation*Quaternion.AngleAxis(-b.plan.roll,Vector3.forward);
        f.cell=Vector3Int.FloorToInt(at);f.contact=false;f.sample=f.state=0;
        return f;
    }
    Outcome NotifyShot(GraphShot b,K kind,GunFrame f,float number)
    {
        var result=Outcome.Observe;
        foreach(var obs in b.plan.observers)
        {
            if(obs.kind!=kind)continue;
            var branch=f;
            branch.Record(obs,number,b.plan.Shape);
            result|=Execute(branch,b.frame.plan.graph.Next(obs.id));
        }
        return result;
    }
    void LeaveTrace(GraphShot b,BarrelProgram.Trail trace,Vector3 at,int step)
    {
        float quantum=ops.IsLiquid(trace.id)?.25f:1;
        float rate=trace.amount*b.plan.coating/quantum;
        int from=Mathf.FloorToInt((step-1)*rate+.00001f);
        int end=Mathf.FloorToInt(step*rate+.00001f);
        var shape=trace.shape;
        if(from==end || shape?.lanes.Length==0)return;
        // Квантуем всю порцию до выбора полосы. Малые дозы не исчезают в широком сечении.
        var rotation=shape==null?b.rotation:b.rotation*Quaternion.AngleAxis(shape.roll-b.plan.roll,Vector3.forward);
        int width=shape?.lanes.Length??1;
        int count=Mathf.Min(width,end-from);
        for(int i=0;i<count;i++)
        {
            var point=shape==null?at:at+rotation*shape.lanes[(from+i)%width].offset;
            int units=1+(end-from-1-i)/width;
            if(reg.kind[trace.id] is MatKind.Gas or MatKind.Effect)
            {
                for(int j=0;j<units;j++)
                    Deposit(point-b.velocity.normalized*(trace.gap/b.plan.frequency*j/units),trace.id);
            }
            else
            {
                int drops=quantum<1?1:units;
                for(int j=0;j<drops;j++)
                    if(fp.TryAddTrail(point,trace.id,default,quantum*units/drops))
                        fp.IlluminateLast(ShotAppearance.Neon(library.materials[trace.id].color,Color.cyan));
            }
        }
    }

    void Travel(GraphShot b,Vector3 step,float dt)
    {
        float length=step.magnitude;
        float end=b.distance+length;
        for(int i=0;i<b.plan.observers.Length;i++)
        {
            var n=b.plan.observers[i];
            if(n.kind is not (K.Timer or K.Distance))continue;
            bool timer=n.kind==K.Timer;
            var (every,limit)=b.periods[i];
            if(b.observations[i]>=limit)continue;
            float from=timer?b.age:b.distance,span=timer?dt:length;
            while(b.observations[i]<limit && every*(b.observations[i]+1)<=from+span+.00001f)
            {
                float at=every*++b.observations[i];
                var f=EventFrame(b,b.position+step*Mathf.Clamp01((at-from)/Mathf.Max(.00001f,span)));
                if(b.farRange>0 && !Loaded(f.cell,out _))continue;
                if(length>.00001f)f.axis=step.normalized;
                f.Record(n,at,b.plan.Shape);Execute(f,f.plan.graph.Next(n.id));
            }
        }
        foreach(var t in b.plan.trails)
        {
            float gap=t.gap/b.plan.frequency;
            for(int j=Mathf.FloorToInt(b.distance/gap)+1;j<=Mathf.FloorToInt(end/gap);j++)
            {
                var at=b.position+step.normalized*(j*gap-b.distance)+b.side*t.shift;
                if(b.farRange>0 && !Loaded(Vector3Int.FloorToInt(at),out _))continue;
                LeaveTrace(b,t,at,j);
            }
        }
        b.distance=end;b.age+=dt;b.position+=step;b.velocity.y-=b.plan.gravity*dt;
    }
    static void SetEnergy(GraphShot b,int j,float value)
    {
        b.energy[j]=value;
        int section=b.plan.lanes[j].section;
        if(section<0)return;
        for(int i=j-1;i>=0 && b.plan.lanes[i].section==section;i--)b.energy[i]=value;
        for(int i=j+1;i<b.energy.Length && b.plan.lanes[i].section==section;i++)b.energy[i]=value;
    }
    // Все участки, достигшие поверхности в один момент, относятся к одному контакту.
    // Это особенно важно при отскоке и сквозном полёте широких фигур.
    bool Strike(GraphShot b,Crossing hit,Vector3 step,ref Vector3Int support,ref float extent)
    {
        var direction=step.normalized;
        int j=hit.lane;
        if(b.energy[j]<=0 || !Loaded(hit.cell,out int idx))return false;
        if(hit.actor)
        {
            if(b.passed?.Contains(hit.target.body)==true)return false;
            var round=b.Round;
            // Центр фигуры в момент первого контакта отличается от точки на поверхности тела.
            var shape=new TissueShot(b.position+step*hit.t,b.rotation,direction,fp.combat.GraphUnit,
                b.plan.lanes,b.plan.sphere,b.energy,b.plan.tissueMultiplier);
            if(fp.combat.Projectile(hit.point,b.velocity,round,b.plan.coating==0?(byte)0:b.substance,0,contact:hit.target,shape:shape))
            {
                if(round.ImpactDamage>0)fx.Burst(hit.point,-direction,b.color,GunCard.Contact,1,b.distance);
                (b.passed??=new()).Add(hit.target.body);
                hitActor?.Invoke();return true;
            }
            return false;
        }
        var c=hit.cell;
        if(b.visited.ContainsKey(c))return false;
        byte m=w.g[idx];
        bool pane=w.PaneAt(idx),body=m==0 && BodyManager.IsBodyCell(w,c.x,c.y,c.z);
        if(pane || body)
        {
            if(pane)fp.BreakPanes(c.x,c.y,c.z,.55f,b.energy[j],b.velocity);
            if(body)BodyManager.Blast(w,fp,c.x,c.y,c.z,.7f,b.energy[j],b.velocity);
            SetEnergy(b,j,0);b.visited[c]=0;return false;
        }
        if(m==0 || Passable(reg,m,0) || reg.kind[m]==MatKind.Effect)return false;
        float cost;
        using(fx.waves.Begin(c,Axis(hit.normal)))
            cost=fp.PierceCell(c,b.energy[j],direction,b.color);
        b.visited[c]=cost;
        SetEnergy(b,j,b.energy[j]-cost);
        if(!float.IsInfinity(cost))
        {
            if(extent==0)support=c;
            extent=Mathf.Max(extent,(c-support).magnitude+2);
            fx.Cell(Center(c),b.color);
        }
        else if(m==fp.hull && b.Round.power<fp.HullThreshold)blocked?.Invoke(fp.HullThreshold-b.Round.power);
        return false;
    }

    static void Orient(GraphShot b)
    {
        var axis=b.velocity.normalized;
        b.rotation=Quaternion.LookRotation(axis)*Quaternion.AngleAxis(b.plan.roll,Vector3.forward);
        b.side=Quaternion.AngleAxis(b.plan.plane,axis)*(b.rotation*Vector3.right);
    }
    static void Separate(GraphShot b,Vector3 point,Vector3 normal)
    {
        float shift=0;
        var axis=Quaternion.Inverse(b.rotation)*normal;
        foreach(var lane in b.plan.lanes)
        {
            float reach=b.plan.sphere?.5f*lane.size.x:.5f*(Mathf.Abs(axis.x)*lane.size.x+Mathf.Abs(axis.y)*lane.size.y+Mathf.Abs(axis.z)*lane.size.z);
            shift=Mathf.Max(shift,reach-Vector3.Dot(lane.offset,axis)-Vector3.Dot(b.position-point,normal));
        }
        b.position+=normal*(shift+.002f);
    }

    // Проверяем только пройденный промежуток между ближними пересечениями.
    // За стеной не произойдёт второй удар, даже если шаг целиком пересёк край окна.
    bool HitFar(GraphShot b,Vector3 step,float from,float to)
    {
        if(b.farRange<=0 || to<=from)return false;
        var round=b.Round;
        round.tissueMultiplier=b.plan.tissueMultiplier;
        for(int i=0;i<b.energy.Length;i++)
        {
            if(b.energy[i]<=0)continue;
            var lane=b.plan.lanes[i];
            var start=b.position+b.rotation*lane.offset;
            round.power=b.energy[i];
            round.size=lane.size.x;
            if(!fp.combat.FarHit(start+step*from,start+step*to,b.velocity,round))continue;
            b.outside=true;
            LastGraphHit=start+step*to;
            GraphContacts++;
            return true;
        }
        return false;
    }

    bool AdvanceGraph(GraphShot b,float dt)
    {
        var p=b.plan;
        float life=b.farRange>0 ? FlightTime(b.farRange,p.speed) : 6;
        if(b.age>=life)return true;
        dt=Mathf.Min(dt,life-b.age);
        // Разрезаем путь в точке начала возврата и на участках поворота.
        bool returning=p.seek?.kind==K.Return;
        if(p.sine>0)dt=Mathf.Min(dt,.4f/(Mathf.Abs(p.hz)*p.frequency));
        if(p.seek!=null && !p.once)dt=Mathf.Min(dt,6f/p.turn);
        Vector3 movement=b.velocity;
        bool arrived=false;
        if(p.seek!=null && !p.once && b.distance>=p.returnAt-.0001f)
        {
            Vector3 goal=returning && p.seek.links[1]==0?b.launch:p.goal;
            if(!returning)goal=new GunValues(EventFrame(b,b.position),this).Vector(p.seek,1);
            Vector3 toGoal=goal-b.position;
            float distance=toGoal.magnitude;
            if(returning && distance<.01f)return true;
            if(distance>.001f)
            {
                float rate=p.turn*Mathf.Deg2Rad;
                b.velocity=Vector3.RotateTowards(b.velocity,toGoal.normalized*b.velocity.magnitude,rate*dt,0);
                Orient(b);
                movement=b.velocity;
                // При развороте ограничиваем радиус дуги, иначе цель навсегда остаётся внутри неё.
                if(returning && Vector3.Dot(movement.normalized,toGoal.normalized)<.9999f)
                    movement=Vector3.ClampMagnitude(movement,distance*rate*.4f);
                else if(returning && movement.magnitude*dt>=distance)
                {
                    dt=distance/movement.magnitude;
                    movement=toGoal/dt;arrived=true;
                }
            }
        }
        var step=movement*dt;
        if(!arrived)step-=Vector3.up*(p.gravity*.5f*dt*dt);
        if(p.sine>0 && !arrived)
        {
            float phase=b.age*p.hz*p.frequency+p.phase,end=phase+dt*p.hz*p.frequency;
            step+=b.side*(p.sine*(Mathf.Sin(end)-Mathf.Sin(phase)));
            if(p.spiral)step+=Vector3.Cross(b.velocity.normalized,b.side)*(p.sine*(Mathf.Cos(end)-Mathf.Cos(phase)));
        }
        // Таймер или отметка пути внутри шага должны исполниться до более позднего контакта.
        float fraction=1;
        float length=step.magnitude;
        if(returning && b.distance<p.returnAt-.0001f && length>0)fraction=Mathf.Min(fraction,(p.returnAt-b.distance)/length);
        for(int i=0;i<p.observers.Length;i++)
        {
            var obs=p.observers[i];
            var (period,limit)=b.periods[i];
            if(obs.kind==K.Timer && b.observations[i]==0)
                fraction=Mathf.Min(fraction,(period-b.age)/dt);
            if(obs.kind==K.Distance && b.observations[i]<limit && length>.00001f)
                fraction=Mathf.Min(fraction,((b.observations[i]+1)*period-b.distance)/length);
        }
        if(b.farRange<=0 && length>b.Range-b.distance)fraction=Mathf.Min(fraction,(b.Range-b.distance)/length);
        fraction=Mathf.Max(.000001f,fraction);
        step*=fraction;dt*=fraction;
        Gather(b,step);
        Vector3Int support=default;
        float extent=0,lastContact=0,checkedUntil=0;
        for(int k=0;k<crossings.Count;k++)
        {
            var hit=crossings[k];
            int j=hit.lane;
            if(b.energy[j]<=0)continue;
            var c=hit.cell;
            if(!Loaded(c,out int idx))continue;
            if(HitFar(b,step,checkedUntil,hit.t))
            {
                if(extent>0)BodyManager.CheckSupport(support.x,support.y,support.z,extent,p.power,step,w);
                return true;
            }
            checkedUntil=hit.t;
            b.outside=false;
            byte m=w.g[idx],state=w.state[idx];
            bool pane=w.PaneAt(idx),body=m==0 && BodyManager.IsBodyCell(w,c.x,c.y,c.z);
            if(!hit.actor)
            {
                if(b.visited.TryGetValue(c,out float old))
                {
                    if(old>0 && m!=0)SetEnergy(b,j,0);
                    continue;
                }
                if(c.y>0 && ReactGraph(b,idx,m))
                {
                    if(b.substance==0){Travel(b,step*hit.t,dt*hit.t);return true;}
                    if(w.g[idx]==0 || reg.kind[w.g[idx]]!=MatKind.Solid){b.visited[c]=0;continue;}
                }
                if(!pane && !body && (Passable(reg,m,0) || reg.kind[m]==MatKind.Effect))continue;
            }
            lastContact=hit.t;
            if(b.touched)
            {
                if(Strike(b,hit,step,ref support,ref extent))
                {
                    Travel(b,step*hit.t,dt*hit.t);return true;
                }
                continue;
            }

            LastGraphHit=hit.point;GraphContacts++;b.touched=true;
            // На теле уже срабатывает сводный эффект повреждения. Вспышка
            // на каждой дробине засвечивала и руки, и сам след попадания.
            if(!hit.actor)fx.Flash(hit.point,b.color,1.3f);
            var f=EventFrame(b,hit.point);
            if(step.sqrMagnitude>1e-10f)f.axis=step.normalized;
            f.center=b.position+step*hit.t;
            f.normal=hit.normal;f.cell=c;f.contact=true;f.sample=hit.actor?hit.sample:m;
            f.state=hit.actor || body?(byte)0:state;
            f.targetType=hit.actor?(hit.target.body==fp.combat.GraphPlayer?4:3):body?1:0;
            if(body && BodyManager.ContactMaterial(w,idx,out byte mat,out _))f.sample=mat;
            if(!hit.actor)SurfaceSpray(hit.point,hit.normal,f.sample,b.color,false);
            var branch=f;
            if(p.contact!=null)branch.Record(p.fire,0,p.Shape);
            int after=k+1;
            while(after<crossings.Count && crossings[after].t<=hit.t+.00001f)after++;
            bool struckActor=false;
            void Impact()
            {
                b.impact=null;
                for(int i=k;i<after;i++)struckActor|=Strike(b,crossings[i],step,ref support,ref extent);
            }
            b.impact=Impact;
            var result=Execute(branch,p.contact);
            result|=NotifyShot(b,K.Contact,f,0);
            if(result==Outcome.Observe)Impact();
            b.impact=null;
            k=after-1;
            bool bounce=b.bounces<p.bounces;
            bool pass=b.through<p.through && (hit.actor || m!=fp.hull && !float.IsInfinity(reg.strength[m]) && !w.IsMixed(idx) && c.y>0);
            bool limited=p.bounces+p.through>0;
            if(result!=Outcome.Replace)w.sound?.Hit(hit.point*w.sound.Scale,hit.actor);
            if(!limited && !struckActor && result!=Outcome.Replace)continue;
            if(extent>0)BodyManager.CheckSupport(support.x,support.y,support.z,extent,b.Round.power,step,w);
            Travel(b,step*hit.t,dt*hit.t);
            if(!bounce && !pass)return true;
            b.retained*=1-p.loss;
            if(struckActor)
            {
                // Сквозной полёт не пополняет энергию, потраченную в теле.
                bool remains=false;
                for(int i=0;i<b.energy.Length;i++)
                {
                    b.energy[i]*=1-p.loss;
                    remains|=b.energy[i]>0;
                }
                if(!remains)return true;
            }
            else Array.Fill(b.energy,p.power*b.retained);
            b.touched=false;
            if(bounce)
            {
                b.bounces++;b.velocity=Vector3.Reflect(b.velocity,hit.normal)*((1-p.loss)*p.elasticity);
                if(b.velocity.sqrMagnitude<1)return true;
                b.visited.Clear();b.passed?.Clear();
                Orient(b);Separate(b,hit.point,hit.normal);
                NotifyShot(b,K.Rebound,EventFrame(b,b.position),b.bounces);
            }
            else
            {
                b.through++;b.velocity*=1-p.loss;
                for(int i=after-1;i>=0 && crossings[i].t>=hit.t-.00001f;i--)
                {
                    var q=crossings[i];
                    if(q.actor)(b.passed??=new()).Add(q.target.body);
                    else if(Loaded(q.cell,out _))b.visited[q.cell]=0;
                }
            }
            return b.velocity.sqrMagnitude<1;
        }
        if(extent>0)BodyManager.CheckSupport(support.x,support.y,support.z,extent,b.plan.power,step,w);
        bool active=false;
        foreach(float energy in b.energy)if(energy>0){active=true;break;}
        if(!active)
        {
            Travel(b,step*lastContact,dt*lastContact);return true;
        }
        if(HitFar(b,step,checkedUntil,1))return true;
        Travel(b,step,dt);
        if(p.lanes.Length==1)fx.Trail(b.position,b.color,.3f,step,true);
        var cell=Vector3Int.FloorToInt(b.position);
        b.outside=!Loaded(cell,out _);
        return arrived && fraction>=1 || b.age>=life-.000001f ||
               (b.farRange>0 ? cell.y<0 : b.distance>=b.Range-.001f || b.outside);
    }
    void StepGraphs(float dt)
    {
        if(dt<=0)return;
        StepGuidance(dt);
        float endTime=graphTime+dt;
        while(waiting.Count>0 && waiting[0].time<=endTime+.000001f)
        {
            var e=waiting[0];waiting.RemoveAt(0);
            graphTime=e.time;
            e.action();
        }
        graphTime=waiting.Count>0?endTime:0;
        StepFields(dt);
        for(int i=0,left=flying.Count;left-->0;)
        {
            var b=flying[i];
            if(b.farRange<=0 && !Loaded(Vector3Int.FloorToInt(b.position),out _)){flying.RemoveAt(i);continue;}
            bool stopped=false;
            float end=b.age+dt;
            while(!stopped && end-b.age>1e-6f)
            {
                float before=b.age;
                int contacts=b.bounces+b.through;
                stopped=AdvanceGraph(b,end-before);
                if(b.completions!=null && (stopped || !b.touched))
                {
                    foreach(var c in b.completions)Resume(c.frame,c.node);
                    b.completions.Clear();
                }
                if(b.age<=before && contacts==b.bounces+b.through)break;
            }
            if(!stopped){i++;continue;}
            flying.RemoveAt(i);
            if(!b.outside)NotifyShot(b,K.Stop,EventFrame(b,b.position),b.distance);
        }
    }
    internal void GraphDots(Action<Vector3,Color32> dot)
    {
        foreach(var b in flying)for(int j=0;j<b.energy.Length;j++)if(b.energy[j]>0)
            dot(b.position+b.rotation*b.plan.lanes[j].offset,b.color);
    }
    Mesh graphSphere;
    void RenderGraphs(float vs)
    {
        int n=0;
        bool sphere=false;
        void Flush()
        {
            if(n==0)return;
            if(sphere && !graphSphere)graphSphere=Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            Draw(n,true,sphere?graphSphere:null);
            n=0;
        }
        foreach(var b in flying)
        for(int j=0;j<b.energy.Length;j++)
        {
            if(b.energy[j]<=0)continue;
            if(sphere!=b.plan.sphere){Flush();sphere=b.plan.sphere;}
            var l=b.plan.lanes[j];
            var tint=b.color;tint.a=0;
            colors[n]=tint;cores[n]=Radiance(b.color,5);edges[n]=Radiance(b.color,2);
            buf[n++]=Matrix4x4.TRS((b.position+b.rotation*l.offset)*vs,b.rotation,l.size*vs);
            if(n==buf.Length)Flush();
        }
        Flush();
    }
}
