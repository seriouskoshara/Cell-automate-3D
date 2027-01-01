using System.Collections.Generic;
using UnityEngine;
using K=GunGraph.Kind;
using Node=GunGraph.Node;
using CellRules;

public partial class Projectiles
{
    static Vector3 CenterOf(GunValues v,Node n,int slot)
    {
        var f=v.frame;
        var center=v.Vector(n,slot);
        return f.point+Vector3.ClampMagnitude(center-f.point,110);
    }
    int CompressMatter(GunValues v,Node n,out Vector3 center,out Rigidbody body)
    {
        body=null;
        var f=v.frame;
        var c=CellAt(f,CenterOf(v,n,2));
        center=Center(c);
        if(c.y<=0 || !Loaded(c,out _))return 0;
        var area=v.Shape(n,1);
        var form=v.Shape(n,4);
        var filter=v.Input(n,3);
        bool Include(Vector3Int at,byte id,bool body)=>Accept(v,filter,new Candidate(Center(at),id,body?1:0));
        var manager=BodyManager.ForCompression(w,ops,reg);
        // В отличие от оболочки у действия нет запаса вещества для ядра.
        var round=new GunRound{radius=BarrelProgram.CompressionSize(v.Set(n,0),f.payload?.radius??1)};
        if(!manager)return 0;
        body=manager.Compress(c,round,0,fp,fx,f.light,v.Set(n,1),
            area==null?null:v.Mask(area),form==null?null:v.Mask(form),filter==null?null:Include,f.run.Report);
        return body?manager.AbsorbedCount:0;
    }
    (Vector3 center,float radius) GraphBlast(GunValues v,Node n)
    {
        var f=v.frame;
        var p=f.payload;
        var center=CenterOf(v,n,2);
        var c=CellAt(f,center);
        if(!Loaded(c,out _))return (center,0);
        GraphBlasts++;
        var shape=v.Shape(n,1);var filter=v.Input(n,3);
        float radius=v.Set(n,0)*(p?.radius??1),scale=v.Set(n,1)*.01f,force=(p?.power??32)*scale*f.Strength;
        float damage=(p?.damage??100)*.2f*scale*f.Strength;
        int falloff=v.Set(n,2);
        if(shape==null && filter==null && falloff==100)
        {
            fp.Explode(c.x,c.y,c.z,radius,force,.6f,f.axis,fx,f.light);
            fp.combat?.Blast(center,radius,damage);
        }
        else
        {
            float fall=falloff*.01f;
            float Factor(float d)=>1-fall*Mathf.Clamp01(d/radius);
            float reach=radius;
            if(shape!=null)foreach(var lane in shape.lanes)reach=Mathf.Max(reach,lane.offset.magnitude+lane.size.z*.5f+1);
            using(fx.waves.Begin(c,Axis(f.normal)))
            foreach(var at in Region(v,shape,center,radius))
            {
                if(!Loaded(at,out int i))continue;
                var cell=AtCell(at,i);
                if(!Accept(v,filter,cell))continue;
                float energy=force*Factor((at-c).magnitude);
                if(energy<=0)continue;
                var dir=at==c?f.axis:((Vector3)(at-c)).normalized;
                if(cell.type==1)BodyManager.Blast(w,fp,at.x,at.y,at.z,.65f,energy,dir);
                else if(w.PaneAt(i))fp.BreakPanes(at.x,at.y,at.z,.65f,energy,dir);
                else if(cell.id!=0)fp.PierceCell(at,energy,dir,f.light);
            }
            if(fp.combat!=null)foreach(var target in fp.combat.GraphActors())
            {
                float unit=fp.combat.GraphUnit;
                var point=target.Bounds.ClosestPoint(center*unit)/unit;
                if(shape!=null)
                {
                    bool hit=false;
                    foreach(var q in shape.Cells())
                    {
                        var world=center+v.Rotation*q;
                        if(!target.Bounds.Contains(world*unit))continue;
                        if(!hit || (world-center).sqrMagnitude<(point-center).sqrMagnitude)point=world;
                        hit=true;
                    }
                    if(!hit)continue;
                }
                var delta=point-center;
                var item=new Candidate(point,0,target==fp.combat.GraphPlayer?4:3,actor:target);
                if(delta.magnitude>reach || !Accept(v,filter,item))continue;
                float strength=Factor(delta.magnitude);
                target.life.Hit(new ActorHit(damage*strength,DamageType.Blast,"Взрыв",point*unit,
                    target.life.ExternalImpulse(delta.normalized*strength*8)));
            }
            foreach(var t in Moving(center,reach))
            {
                if(t.type!=2 || !Accept(v,filter,t))continue;
                var d=t.point-center;
                if(shape!=null && !shape.Contains(Quaternion.Inverse(v.Rotation)*d))continue;
                t.Push(fp,d.normalized*(force*Factor(d.magnitude)));
            }
            BodyManager.CheckSupport(c.x,c.y,c.z,reach,force,f.axis,w);
        }
        fx.Burst(center,f.normal,f.light,GunCard.Blast,radius,0);
        w.sound?.Blast(center*w.sound.Scale,radius);
        return (center,radius);
    }
    int ReplaceMatter(GunValues v,Node n,out Vector3 center)
    {
        int changed=0,limit=v.Set(n,0);
        byte id=v.Matter(n,1);
        var shape=v.Shape(n,3);center=CenterOf(v,n,4);
        foreach(var c in Region(v,shape,center,0))
        {
            if(!Loaded(c,out int i) || c.y<=0 || w.PaneAt(i) || w.IsMixed(i))continue;
            var target=AtCell(c,i);
            byte old=target.id;
            if(old==0 || old==id || old==fp.hull || float.IsInfinity(reg.strength[old]) ||
                !Accept(v,v.Input(n,2),target))continue;
            if(target.type==1)
            {
                if(BodyManager.ConvertBody(w,i,id,fp.hull))ops.Create(i,id);
                else if(!BodyManager.ContactMaterial(w,i,out byte current,out _) || current!=id)continue;
            }
            else {fp.ForgetDamage(i);ops.Transform(i,id);}
            w.TouchAwake(i);
            if(++changed>=limit)break;
        }
        BodyManager.FinishConversion(w);
        return changed;
    }
    static Dictionary<Vector3Int,int> Depths(HashSet<Vector3Int> cells)
    {
        var depth=new Dictionary<Vector3Int,int>();
        var next=new Queue<Vector3Int>();
        Vector3Int[] dirs={Vector3Int.left,Vector3Int.right,Vector3Int.up,Vector3Int.down,Vector3Int.forward,Vector3Int.back};
        foreach(var c in cells)
        foreach(var d in dirs)
        {
            if(cells.Contains(c+d))continue;
            depth[c]=0;next.Enqueue(c);break;
        }
        while(next.Count>0)
        {
            var c=next.Dequeue();
            foreach(var d in dirs)
            {
                var other=c+d;
                if(!cells.Contains(other) || depth.ContainsKey(other))continue;
                depth[other]=depth[c]+1;next.Enqueue(other);
            }
        }
        return depth;
    }

    int Release(GunValues v,Node n,out Vector3 actual)
    {
        var f=v.frame;var p=f.payload;
        var shape=v.Shape(n,4);
        bool inherit=shape==null && n.values[2]==1 && f.contact;
        if(inherit)shape=p.Shape;
        Vector3 center=inherit && n.links[5]==0?f.center:CenterOf(v,n,5);
        actual=center;
        var c=CellAt(f,center);
        if(!Loaded(c,out int centerIndex))return 0;
        var dist=v.Input(n,2);var filter=v.Input(n,3);
        float dose=v.Set(n,0),prior=p?.priorVolume??0;
        // Округление на границах долей сохраняет общую дозу дробного залпа.
        int amount=Mathf.FloorToInt(dose*(prior+(p?.volumeScale??1))+.00001f)-Mathf.FloorToInt(dose*prior+.00001f);
        if(amount<=0)return 0;
        byte id=v.Matter(n,1);
        Vector3 normal=f.contact?f.normal:f.axis;
        Vector3 velocity=(n.links[6]==0?normal:v.Vector(n,6))*v.Set(n,1)*(p?.kick??1);
        bool scatter=dist?.kind==K.Fill,layers=dist?.kind==K.Layers;
        bool random=scatter && dist.values[2]==1;
        int gap=scatter?v.Set(dist,0):1;
        float density=scatter?v.Set(dist,1)*.01f:1;
        float fraction=layers?v.Set(dist,0)*.01f:0;
        var points=new List<Vector3>();
        var basis=shape==null?Quaternion.LookRotation(normal):v.Rotation;
        var local=Quaternion.Inverse(basis);
        Dictionary<Vector3Int,int> depth=null;
        if(shape==null)
        {
            bool atHit=f.contact && center==f.point;
            if(!Accept(v,filter,atHit?new Candidate(f.point,f.sample,f.targetType):AtCell(c,centerIndex)))return 0;
            int side=Mathf.CeilToInt(Mathf.Sqrt(amount));
            for(int j=0;j<amount;j++)
            {
                float angle=j*2.39996323f;
                if(random)angle=2*Mathf.PI*RuleBook.Roll(RuleBook.Mix((uint)(j+dist.values[3]*521)));
                Vector3 d=scatter && !random?new Vector3(j%side-(side-1)*.5f,j/side-(side-1)*.5f,0)*gap:
                    new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*Mathf.Sqrt(j)*gap;
                points.Add(center+normal*(atHit?.55f:0)+basis*d);
            }
        }
        else
        {
            var cells=new HashSet<Vector3Int>(Region(v,shape,center,0));
            if(layers && dist.interval==0 || dist?.kind==K.Filling && dist.value==1)depth=Depths(cells);
            foreach(var at in cells)
            {
                if(!Editable(at,out int i) || w.g[i]!=0 || !Accept(v,filter,AtCell(at,i)))continue;
                var d=at-c;
                if(scatter && !random && (d.x%gap!=0 || d.y%gap!=0 || d.z%gap!=0))continue;
                points.Add(Center(at));
            }
        }
        float Order(Vector3 a)
        {
            var d=a-center;
            if(random)return RuleBook.Roll(RuleBook.Mix((uint)(d.GetHashCode()+dist.values[3])));
            if(depth!=null)return depth[Vector3Int.FloorToInt(a)]-d.sqrMagnitude*.00001f;
            if(layers)
            {
                var q=local*d;
                return dist.interval switch{1=>Mathf.Abs(Mathf.FloorToInt(q.y)&1),2=>Mathf.Atan2(q.y,q.x),_=>-d.sqrMagnitude};
            }
            return dist?.kind==K.Filling?dist.value switch{1=>-d.sqrMagnitude,2=>d.y,3=>Vector3.Dot(d,f.axis),_=>d.sqrMagnitude}:d.sqrMagnitude;
        }
        points.Sort((a,b)=>
        {
            int k=Order(a).CompareTo(Order(b));
            if(k==0)k=a.y.CompareTo(b.y);
            if(k==0)k=a.z.CompareTo(b.z);
            return k==0?a.x.CompareTo(b.x):k;
        });
        int created=0,second=Mathf.RoundToInt(Mathf.Min(amount,points.Count)*fraction);
        byte other=layers?v.Matter(dist,0):id;
        if(layers && points.Count>amount)
        {
            // Доля относится ко всей фигуре. При малой дозе берём точки
            // из обеих частей, иначе вся порция окажется в первом слое.
            int cut=Mathf.RoundToInt(points.Count*fraction);
            var sample=new List<Vector3>(amount);
            void Take(int start,int length,int count)
            {
                for(int j=0;j<count;j++)sample.Add(points[start+Mathf.FloorToInt((j+.5f)*length/count)]);
            }
            Take(0,cut,second);
            Take(cut,points.Count-cut,amount-second);
            points=sample;
        }
        var placed=random && shape!=null && gap>1?new List<Vector3>():null;
        for(int i=0;i<points.Count && created<amount;i++)
        {
            if(scatter && density<1 && RuleBook.Roll(RuleBook.Mix((uint)(i+dist.values[3]*521)))>=density)continue;
            var at=points[i];
            if(placed!=null && placed.Exists(q=>(q-at).sqrMagnitude<gap*gap))continue;
            if(!EmitSubstance(at,created<second?other:id,velocity,true))continue;
            placed?.Add(at);created++;
        }
        return created;
    }
    void GrowMatter(GunValues v,Node n)
    {
        var f=v.frame;
        byte id=v.Matter(n,2);
        var center=CenterOf(v,n,4);
        var filter=v.Input(n,3);
        int generation=0,created=0;
        int generations=v.Set(n,0),threshold=v.Set(n,2),limit=v.Set(n,4);
        float interval=v.Set(n,1)*.01f;
        bool launches=v.g.Launches(v.g.Next(n.id));
        // Между поколениями окно мира может сдвинуться. Храним мировые клетки.
        var grown=new HashSet<Vector3Int>();
        var seed=CellAt(f,center);
        if(n.links[4]==0 && f.contact && f.targetType==0 &&
            Loaded(seed,out int wall) && w.g[wall]!=0)
        {
            var outside=seed+Axis(f.normal);
            if(Editable(outside,out int free) && w.g[free]==0)
            {
                seed=outside;
                center=Center(seed);
            }
        }
        var area=new List<Vector3Int>(Region(v,v.Shape(n,1),center,0));
        if(filter==null && area.Contains(seed) && Loaded(seed,out int root) && w.g[root]!=0)grown.Add(seed);
        var next=new List<(Vector3Int cell,int index)>();
        void Step()
        {
            next.Clear();
            foreach(var cell in area)
            {
                if(!Editable(cell,out int i) || w.g[i]!=0)continue;
                int count=0;
                for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
                {
                    int d=x*x+y*y+z*z;
                    if(d==0 || n.values[3]==0 && d!=1)continue;
                    var other=cell+new Vector3Int(x,y,z);
                    if(!Loaded(other,out int j))continue;
                    var neighbor=AtCell(other,j);
                    if(grown.Contains(other) && (neighbor.id==id || other==seed && neighbor.id!=0) ||
                        filter!=null && neighbor.id!=0 && Accept(v,filter,neighbor))count++;
                }
                if(count>=threshold || generation==0 && filter==null && cell==seed)next.Add((cell,i));
                if(next.Count+created>=limit)break;
            }
            foreach(var (cell,i) in next){ops.Create(i,id);w.TouchAwake(i);grown.Add(cell);created++;}
            if(++generation<generations && next.Count>0 && created<limit)Later(f,interval,Step,launches);
            else {f.Record(n,created,at:center);Resume(f,n);}
        }
        Later(f,interval,Step,launches);
    }

    sealed class Field
    {
        internal GunValues values;
        internal Node node;
        internal GraphShape shape;
        internal Vector3 center,axis;
        internal float radius,force,time,duration,previous,extent,falloff;
        internal bool lockTrigger;
        internal Quaternion rotation;
        internal readonly HashSet<long> hit=new();
    }
    readonly List<Field> fields=new();
    void StartField(GunValues v,Node n)
    {
        var f=v.frame;var p=f.payload;
        var field=new Field{node=n,values=v,shape=v.Shape(n,1),center=CenterOf(v,n,2),axis=v.Vector(n,4),
            radius=v.Set(n,0)*(p?.radius??1),force=(p?.power??32)*(p?.kick??1)*v.Set(n,1)*.01f*f.Strength,duration=v.Set(n,3)*.01f*(p?.duration??1)};
        if(n.kind==K.Front)field.duration=field.radius/v.Set(n,3)*(p?.duration??1);
        field.falloff=v.Set(n,2)*.01f;
        field.rotation=Quaternion.LookRotation(field.axis);
        if(field.shape!=null)foreach(var lane in field.shape.lanes)
            field.extent=Mathf.Max(field.extent,lane.offset.magnitude+lane.size.z*.5f+1);
        if(field.duration>0)
        {
            field.lockTrigger=!f.flight && v.g.Launches(v.g.Next(n.id));
            if(field.lockTrigger)f.run.owner.HoldFire();
            fields.Add(field);
        }
        else {Pulse(field,1);CompleteField(field);}
    }
    void CompleteField(Field field)
    {
        var f=field.values.frame;
        f.Record(field.node,field.radius,at:field.center);
        Resume(f,field.node);
    }
    void StepFields(float dt)
    {
        for(int i=0,left=fields.Count;left-->0;)
        {
            var field=fields[i];
            float h=Mathf.Min(dt,field.duration-field.time);
            field.previous=field.time;field.time+=h;
            Pulse(field,field.node.kind==K.Front?1:h);
            if(field.time<field.duration){i++;continue;}
            fields.RemoveAt(i);
            if(field.lockTrigger)field.values.frame.run.owner.ReleaseFire();
            CompleteField(field);
        }
    }
    void Pulse(Field field,float scale)
    {
        var n=field.node;var v=field.values;
        bool front=n.kind==K.Front;
        if(!front)field.hit.Clear();
        float radius=field.radius*(front?field.time/field.duration:1);
        float previous=front?field.radius*field.previous/field.duration:0;
        bool movingShape=front && field.shape!=null;
        bool Crossed(Vector3 delta)
        {
            var local=Quaternion.Inverse(field.rotation)*delta;
            local=Quaternion.AngleAxis(-field.shape.roll,Vector3.forward)*local;
            foreach(var l in field.shape.lanes)
            {
                var q=local-l.offset;
                if(Mathf.Abs(q.x)<=.5f && Mathf.Abs(q.y)<=.5f &&
                    q.z>=previous-l.size.z*.5f && q.z<=radius+l.size.z*.5f)return true;
            }
            return false;
        }
        void Apply(Candidate target)
        {
            var d=target.point-field.center;
            float distance=d.magnitude;
            if(movingShape)
            {
                if(!Crossed(d))return;
                distance=Mathf.Clamp(Vector3.Dot(d,field.axis),0,radius);
            }
            else if(distance>radius || distance<previous ||
                field.shape!=null && !field.shape.Contains(Quaternion.Inverse(field.rotation)*d))return;
            if(!Accept(v,v.Input(n,3),target) || !field.hit.Add(target.Key(fp)))return;
            var radial=distance>.001f?d/distance:field.axis;
            Vector3 direction=n.links[4]==0 && !movingShape?radial:field.axis;
            if(n.kind==K.Pull)direction=-direction;
            if(n.kind==K.Vortex)
            {
                var planar=Vector3.ProjectOnPlane(d,field.axis).normalized;
                direction=Vector3.Cross(field.axis,planar)*(v.Set(n,5)*.01f)-radial*(v.Set(n,4)*.01f);
            }
            float fade=1-distance/field.radius*field.falloff;
            target.Push(fp,direction*(field.force*fade*scale));
        }
        float mid=(previous+radius)*.5f;
        Vector3 search=movingShape?field.center+field.axis*mid:field.center;
        float reach=movingShape?field.extent+radius-mid:radius;
        foreach(var target in Moving(search,reach))Apply(target);
        var bodies=BodyManager.InWorld(w);
        if(!bodies || !bodies.HasContacts(w))return;
        foreach(int i in bodies.GraphCells)
        {
            if(!w.chunkLoaded[w.ChunkOf(i)])continue;
            w.Coords(i,out int x,out int y,out int z);
            var c=new Vector3Int(x,y,z);
            if((Center(c)-search).sqrMagnitude<=reach*reach)Apply(AtCell(c,i));
        }
    }
}
