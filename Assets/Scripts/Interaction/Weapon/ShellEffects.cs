using UnityEngine;
using System.Collections.Generic;

// Действия оболочек используют те же операции создания, обмена и превращения, что и мир.
public partial class Projectiles
{
    internal Vector3 ownerPosition;
    readonly ShotProgram contactProgram=new();
    readonly List<Emitter> emitters=new();
    struct Emitter
    {
        internal P p;
        internal float time,interval;
        internal List<Vector3Int> active;
        internal int left,index;
    }
    internal int EmitterCount=>emitters.Count;

    bool Editable(Vector3Int q,out int i)
    {
        i=-1;
        if(q.y<=0 || !w.In(q.x,q.y,q.z) || BodyManager.IsBodyCell(w,q.x,q.y,q.z)) return false;
        i=w.Idx(q.x,q.y,q.z);
        if(!w.chunkLoaded[w.ChunkOf(i)] || w.PaneAt(i)) return false;
        byte id=w.g[i];
        return id==0 || (id!=fp.hull && !float.IsInfinity(reg.strength[id]));
    }

    static Vector3Int Axis(Vector3 d)
    {
        if(Mathf.Abs(d.x)>=Mathf.Max(Mathf.Abs(d.y),Mathf.Abs(d.z))) return d.x<0 ? Vector3Int.left : Vector3Int.right;
        if(Mathf.Abs(d.y)>=Mathf.Abs(d.z)) return d.y<0 ? Vector3Int.down : Vector3Int.up;
        return d.z<0 ? Vector3Int.back : Vector3Int.forward;
    }

    // Один цикл генератора расходует объём данной ветви. Давление переносит
    // источник в стену только после фактического разрушения следующего слоя.
    void Generate(ref Emitter e)
    {
        var p=e.p;
        var q=Vector3Int.FloorToInt(p.pos);
        Vector3 back=-p.vel.normalized;
        var mouth=Outlet(p);
        if(Editable(q,out int cell) && w.g[cell]!=0)
        {
            float power=p.round.power;
            if(fp.count<fp.cap && fp.BreakLayer(cell,ref power) &&
                fp.Eject(cell,mouth,back*(12*p.round.impulse)))
            {
                fp.IlluminateLast(p.look.Impact,false);
                e.p.lastFree=p.pos;
                e.p.pos+=Axis(p.vel);
                mouth=p.pos;
            }
        }
        var side=p.side.sqrMagnitude>.01f ? p.side : Vector3.right;
        var up=Vector3.Cross(back,side);
        int n=Mathf.CeilToInt(p.round.volume);
        for(int i=0;i<n;i++)
        {
            float angle=(e.index*n+i)*2.399963f;
            Vector3 offset=side*Mathf.Cos(angle)+up*Mathf.Sin(angle);
            Vector3 dir=(back+offset*(p.round.radius*.25f)).normalized;
            var at=mouth+offset*Mathf.Min(.4f,p.round.radius*.1f);
            float amount=p.round.volume/n;
            if(reg.kind[p.body] is MatKind.Effect or MatKind.Gas ||
                !fp.TryAddTrail(at,p.body,dir*Mathf.Min(240,12*p.round.impulse),amount,coating:p.round.Coating))
                Fill(p,amount);
            else fp.IlluminateLast(p.look.core);
        }
    }

    static readonly Vector3Int[] neighbors={Vector3Int.right,Vector3Int.left,Vector3Int.up,
        Vector3Int.down,Vector3Int.forward,Vector3Int.back};

    // Только реальные соседи могут стать новым очагом. Новое поколение
    // подключается со следующего цикла. Пустоты останавливают распространение.
    void Replicate(ref Emitter e)
    {
        var p=e.p;
        var center=Vector3Int.FloorToInt(p.pos);
        float radius2=p.round.radius*p.round.radius;
        var active=e.active;
        bool Convert(Vector3Int q)
        {
            if((q-center).sqrMagnitude>radius2 || !Editable(q,out int i)) return false;
            byte old=w.g[i];
            if(old==0 || old==p.body || fp.Resistance(i)>p.round.power) return false;
            ops.Transform(i,p.body);
            fx.Cell(Center(q),p.look.core,.28f,1.06f);
            fp.ForgetDamage(i);
            w.TouchAwake(i);
            active.Add(q);
            return true;
        }
        if(e.index==0)
        {
            int seeds=Mathf.CeilToInt(p.round.volume);
            int reach=Mathf.CeilToInt(p.round.radius);
            for(int k=0;k<=reach && active.Count<seeds;k++)
            for(int y=-k;y<=k && active.Count<seeds;y++)
            for(int z=-k;z<=k && active.Count<seeds;z++)
            for(int x=-k;x<=k && active.Count<seeds;x++)
            {
                if(Mathf.Max(Mathf.Abs(x),Mathf.Max(Mathf.Abs(y),Mathf.Abs(z)))!=k) continue;
                Convert(center+new Vector3Int(x,y,z));
            }
            return;
        }
        int count=active.Count;
        for(int j=0;j<count;j++)
        {
            var q=active[j];
            if(!Editable(q,out int i) || w.g[i]!=p.body) continue;
            for(int n=0;n<6;n++)
                if(Convert(q+neighbors[(n+j+e.index)%6])) break;
        }
    }

    void Emit(ref Emitter e)
    {
        if(e.active==null)
        {
            Generate(ref e);
            fx.Flash(Outlet(e.p),e.p.look.Impact,.8f,4);
            Pulse(e.p,Outlet(e.p),GunCard.Generator,-e.p.vel);
        }
        else
        {
            int before=e.active.Count;
            Replicate(ref e);
            if(e.active.Count>before)Pulse(e.p,Center(e.active[before]),GunCard.Replicator,-e.p.vel);
        }
        e.index++;
        e.left--;
    }

    void TickEmitters(float dt)
    {
        for(int i=emitters.Count-1;i>=0;i--)
        {
            var e=emitters[i];
            e.time-=dt;
            while(e.time<=0 && e.left>0)
            {
                using var light=ContactWave(e.p,Vector3Int.FloorToInt(e.p.pos));
                Emit(ref e);
                e.time+=e.interval;
            }
            if(e.left==0) emitters.RemoveAt(i);
            else emitters[i]=e;
        }
    }

    bool Special(P p,Vector3Int c)
    {
        if(p.body==0 || p.body>=reg.n) return false;
        switch(p.round.payload)
        {
            case GunCard.Exchange: ExchangeAt(p,c);break;
            case GunCard.Convert:
                ConvertCells(c,p.body,p.round.radius,p.look.core);
                Pulse(p,p.lastFree??p.pos,GunCard.Convert,-p.vel);
                Release(p,false);
                break;
            case GunCard.Spray: Release(p,false,true);break;
            case GunCard.Generator:
            case GunCard.Replicator:
                float seconds=5*p.round.Duration;
                int count=Mathf.Clamp(Mathf.CeilToInt(4*seconds*p.round.Rate),1,128);
                var e=new Emitter { p=p, left=count, interval=seconds/count };
                if(p.round.payload==GunCard.Replicator) e.active=new List<Vector3Int>();
                Emit(ref e);
                e.time=e.interval;
                if(e.left>0) emitters.Add(e);
                break;
            case GunCard.Compressor:
                var manager=BodyManager.ForCompression(w,ops,reg);
                if(manager && manager.Compress(c,p.round,p.body,fp,fx,p.look.Impact))
                {
                    Pulse(p,Center(c),GunCard.Compressor,-p.vel);
                    if(fp.combat?.Compress(Center(c),p.round,p.body,p.effect,p.source)==true)
                        hitActor?.Invoke();
                }
                break;
            case GunCard.Displacer:
            case GunCard.Absorber: WorkArea(p,c);break;
            default:return false;
        }
        return true;
    }

    internal void ActivateRemote()
    {
        for(int k=count-1;k>=0;k--)
        {
            P p=a[k];
            if(p.source!=0 || p.round.trigger!=GunCard.Remote || p.round.delay>0) continue;
            Remove(k);
            Finish(p,GunCard.Remote);
        }
    }

    void Seek(ref P p)
    {
        p.nextSeek=p.age+.08f;
        var c=Vector3Int.FloorToInt(p.pos);
        float best=81;
        for(int y=-8;y<=8;y++)
        for(int z=-8;z<=8;z++)
        for(int x=-8;x<=8;x++)
        {
            var offset=new Vector3Int(x,y,z);
            var q=c+offset;
            if(offset.sqrMagnitude>=best || !w.In(q.x,q.y,q.z) || w.g[w.Idx(q.x,q.y,q.z)]!=p.round.seek) continue;
            best=offset.sqrMagnitude;
            p.target=(Vector3)q+Vector3.one*.5f;
        }
        p.tracking=best<81;
    }

    // Столкновение с веществом. Защищённые слои никогда не простреливаются насквозь.
    bool Deflect(ref P p,Vector3Int cell,Vector3 before)
    {
        ref var r=ref p.round;
        if(r.pierces>0 && Editable(cell,out int i) && w.g[i]!=0)
        {
            float cost=Mathf.Max(.25f,reg.strength[w.g[i]]);
            if(r.toughness>=cost)
            {
                r.pierces--;
                r.toughness-=cost;
                using var impact=ContactWave(p,cell);
                if(reg.kind[w.g[i]]==MatKind.Solid)
                    fp.BreakVoxel(Center(cell),w.g[i],DebrisKind.Pierce,default,p.vel,r.ContactEnergy,1,
                        default,default);
                ops.Clear(i);
                w.TouchAwake(i);
                p.vel*=.85f;
                return true;
            }
        }
        bool shell=r.payload==GunCard.Reflector && r.trigger==GunCard.Contact;
        if(!shell && r.bounces<=0 || r.elasticity<=0 || r.toughness<=0) return false;
        var normal=Axis(Vector3Int.FloorToInt(before)-cell);
        byte surface=w.g[w.Idx(cell.x,cell.y,cell.z)];
        float bounce=r.elasticity;
        if(shell && surface!=0) bounce=Mathf.Sqrt(bounce*library.materials[surface].Elasticity);
        var velocity=Vector3.Reflect(p.vel,normal)*bounce;
        if(velocity.sqrMagnitude<4) return false;
        using var bounceLight=ContactWave(p,cell);
        if(shell)
        {
            float cost=Mathf.Max(.5f,p.vel.magnitude*.025f);
            if(r.toughness<=cost) return false;
            r.toughness-=cost;
            fp.Explode(cell.x,cell.y,cell.z,r.radius,r.power,.6f,p.vel,fx,default);
            r.power*=bounce;
            r.damage*=bounce;
            float amount=ops.IsLiquid(p.body) ? r.volume*.5f : Mathf.Floor(r.volume*.5f);
            r.volume-=amount;
            if(amount>0) Fill(p,amount,escape:velocity.normalized);
        }
        else {r.bounces--;r.toughness-=p.vel.magnitude*.025f;}
        fx.Flash(before,p.look.Impact,1.12f,8);
        Pulse(p,before,GunCard.Reflector,velocity);
        if(p.Neon && p.distance>0)EndTrail(p,before);
        p.trailStart=before;
        p.nextLight=p.distance+.35f;
        p.lastFree=null;
        p.pos=before;
        p.vel=velocity;
        p.side=Vector3.Cross(Vector3.up,p.vel).normalized;
        return true;
    }

    // Вторая стадия получает снимок входа. Ограничение относится ко всему выстрелу.
    bool ContactStage(P p,Vector3 before,bool actor=false)
    {
        if(p.round.onImpact==null) return false;
        using var contact=actor?default:ContactWave(p,Vector3Int.FloorToInt(p.pos));
        if(p.Neon && p.distance>0)EndTrail(p,before);
        var deferred=p.round.onImpact;
        p.round.onImpact=null;
        contactProgram.limit=Mathf.Max(1,p.round.impactLimit);
        contactProgram.Begin(p.round,null,0,true);
        foreach(var step in deferred) contactProgram.Apply(step);
        var shot=new Shotgun.Shot{branches=contactProgram.Snapshot(),muzzles=1,copies=contactProgram.Count};
        for(int i=0;i<shot.Count;i++)
        {
            var r=shot.Branch(i);
            var offset=shot.SplitOffset(i);
            var dir=Quaternion.LookRotation(p.vel)*new Vector3(offset.x,offset.y,1).normalized;
            var child=p;
            child.pos=before;
            child.trailStart=before;
            child.vel=dir*p.vel.magnitude;
            child.round=r;
            child.look=Appearance(child);
            child.nextLight=child.distance+.65f;
            child.trail=GunMaterial.Resolve(r.trail,library,reg);
            for(int j=p.round.trails?.Length??0;j<(r.trails?.Length??0);j++)
                TrailAt(child,r.trails[j],1,before);
            if(r.trigger==GunCard.Immediate) Finish(child,GunCard.Immediate);
            else Enqueue(child);
        }
        return true;
    }

    void TrailAt(P p,TrailDose t,int sample,Vector3 pos)
    {
        byte id=GunMaterial.Resolve(t.type,library,reg);
        if(!t.side) Trace(pos,id,t.amount,sample);
        else
        {
            Trace(pos+p.side*2,id,t.amount*.5f,sample);
            Trace(pos-p.side*2,id,t.amount*.5f,sample);
        }
    }

    void Enqueue(P p)
    {
        if(count==a.Length) System.Array.Resize(ref a,count*2);
        a[count++]=p;
    }
}
