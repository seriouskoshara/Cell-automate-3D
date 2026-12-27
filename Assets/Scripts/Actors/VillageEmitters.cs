using UnityEngine;

public enum Emission { Continuous, Trail, Touch, Wound, Jet, Pulse, Projectile, Death }

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal byte substance;
        internal Emission emission;
        internal float reserve=12, accumulator;
        internal Vector3 lastDrop;
        internal bool hurt;
    }
    internal int emitted;

    void SetEmitter(Creature c, SimRandom random)
    {
        if(config.substances==null || config.substances.Length==0 || !library) return;
        string name=config.substances[random.Ri(config.substances.Length)];
        int index=library.materials.FindIndex(m=>m.name==name);
        if(index<=0 || index>=255) return;
        c.substance=(byte)index;
        c.emission=(Emission)random.Ri(8);
    }

    float Accumulation(Creature c,float dt,System.Collections.Generic.List<StatStep> steps=null)
    {
        int level=c.Level(Mutation.Emitter);
        return StatValue.Start(Stat.EmissionRate,dt*config.rate,steps,StatSource.Run)
            .Apply(StatSource.Trait,StatOp.Multiply,level,(int)Mutation.Emitter,level).value;
    }

    void Emit(Creature c,float dt,bool death)
    {
        if(c.substance==0 || c.substance>=registry.n || shooter==null) return;
        var mode=c.emission;
        if(death!=(mode==Emission.Death)) return;
        c.reserve=Mathf.Min(12,c.reserve+dt*config.refill);
        c.accumulator=Mathf.Min(12,c.accumulator+Accumulation(c,dt));
        if(death) c.accumulator=c.reserve;
        if(c.reserve<1 || c.accumulator<1) return;
        var foe=c.target;
        var to=foe==null ? Vector3.zero : foe.Bounds.center-c.body.Bounds.center;
        if(mode is Emission.Touch or Emission.Jet or Emission.Projectile &&
            (foe==null || !Clear(c.body.Bounds.center,foe.Bounds.center))) return;
        if(mode==Emission.Trail && (c.lastDrop-c.position).sqrMagnitude<vs*vs ||
            mode==Emission.Wound && !c.hurt ||
            mode==Emission.Pulse && c.accumulator<5 ||
            mode is Emission.Jet or Emission.Projectile && !c.visible) return;
        if(mode==Emission.Touch)
        {
            if(to.magnitude>foe.radius+c.body.radius+vs) return;
            foe.life.surface.Apply(c.substance,.3f,registry.surfaces);
            c.reserve--; c.accumulator--;return;
        }
        int count=mode is Emission.Pulse or Emission.Death or Emission.Wound ?
            Mathf.FloorToInt(Mathf.Min(c.reserve,c.accumulator)) : 1;
        c.hurt=false;
        for(int i=0;i<count;i++)
        {
            Vector3 direction=Quaternion.Euler(0,360f*i/count,0)*Vector3.forward;
            if(mode==Emission.Trail && c.body.Actor) direction=-c.body.Actor.transform.forward;
            if(mode is Emission.Jet or Emission.Projectile) direction=to.normalized;
            Vector3 cell=(c.body.Bounds.center+direction*(c.body.radius+vs))/vs;
            var q=Vector3Int.FloorToInt(cell);
            if(!world.In(q.x,q.y,q.z) || !Loaded(cell*vs) || BodyManager.IsBodyCell(q.x,q.y,q.z)) continue;
            int idx=world.Idx(q.x,q.y,q.z);
            if(world.g[idx]!=0 || world.PaneAt(idx)) continue;
            if(registry.kind[c.substance] is MatKind.Effect or MatKind.Gas)
            {
                ops.Create(idx,c.substance);
                world.TouchAwake(idx);
            }
            else
            {
                float speed=mode switch { Emission.Jet=>28,Emission.Projectile=>60,Emission.Trail=>0,_=>6 };
                if(!shooter.Emit(cell,c.substance,direction*speed)) continue;
            }
            if(i==0 && mode!=Emission.Trail) world.sound?.EmissionSound(c.position,c.substance);
            c.reserve--;c.accumulator--;c.lastDrop=c.position;emitted++;
        }
    }
}
