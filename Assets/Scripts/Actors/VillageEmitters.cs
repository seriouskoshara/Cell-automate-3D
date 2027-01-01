using UnityEngine;

public enum Emission { Continuous, Trail, Touch, Wound, Jet, Pulse, Projectile, Death }

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal byte substance;
        internal int activeGland;
        internal readonly System.Collections.Generic.Dictionary<int,(float accumulator,Vector3 last)> outlets=new();
        internal Emission emission;
        internal float reserve=12, accumulator;
        internal Vector3 lastDrop;
        internal bool hurt;
    }
    internal int emitted;

    // The material table belongs to the current session. A channel can be
    // selected every frame, so avoid a capturing FindIndex for every sac.
    readonly System.Collections.Generic.Dictionary<string,byte> glandMaterials=new();
    byte GlandMaterial(string name)
    {
        if(glandMaterials.TryGetValue(name,out byte value))return value;
        for(int i=1;i<library.materials.Count && i<255;i++)
            if(library.materials[i].name==name)return glandMaterials[name]=(byte)i;
        return glandMaterials[name]=0;
    }

    void SetEmitter(Creature c, SimRandom random)
    {
        if(config.substances==null || config.substances.Length==0 || !library) return;
        string name=config.substances[random.Ri(config.substances.Length)];
        int index=library.materials.FindIndex(m=>m.name==name);
        if(index<=0 || index>=255) return;
        c.substance=(byte)index;
        c.emission=(Emission)random.Ri(8);
    }

    // Grown sacs use the settlement material registry. Electrical contacts use
    // a direct damage channel, never a randomly selected liquid.
    void ConnectGland(Creature c,string program)
    {
        if(!library)return;
        string name=program switch {
            "SpitFan"=>"Acid","PitchMaw"=>"Oil","SmokeHood"=>"Smoke",
            "Silk" or "Glue"=>"Mud","Slime" or "Ink"=>"Oil","Foam" or "Squid"=>"Water",
            "Gas" or "Spore"=>"Smoke","Jet"=>"Blood","Electric" or "Ray"=>"Water",_=>program};
        c.substance=GlandMaterial(name);
        c.emission=program switch {
            "Fire" or "Acid" or "Squid" or "Glue"=>Emission.Jet,
            "Oil" or "Slime" or "Silk"=>Emission.Trail,
            "Electric" or "Ray"=>Emission.Touch,
            "Spore" or "Gas" or "Foam"=>Emission.Pulse,
            "Ink" or "Jet" or "SmokeHood"=>Emission.Wound,
            "Water"=>Emission.Continuous,_=>Emission.Projectile};
    }

    float Accumulation(Creature c,float dt,System.Collections.Generic.List<StatStep> steps=null)
    {
        int level=c.Level(Mutation.Emitter);
        return StatValue.Start(Stat.EmissionRate,dt*config.rate,steps,StatSource.Run)
            .Apply(StatSource.Trait,StatOp.Multiply,level,(int)Mutation.Emitter,level).value;
    }

    void Emit(Creature c,float dt,bool death)
    {
        if(c.effects?.hasGland==true)
        {
            if(c.anatomy==null || death)return;
            bool hurt=c.hurt;
            int ranged=0;
            foreach(int id in c.effects.glands)
            {
                var gland=c.anatomy.nodes[id];
                c.outlets.TryGetValue(id,out var channel);
                c.activeGland=id;ConnectGland(c,gland.program);
                c.hurt=hurt;c.reserve=gland.fill;
                c.lastDrop=channel.last;c.accumulator=channel.accumulator;
                Discharge(c,dt,false,gland);
                c.outlets[id]=(c.accumulator,c.lastDrop);
                if(c.emission is Emission.Jet or Emission.Projectile && c.reserve>=1)ranged=id;
            }
            // Formation reads a single representative outlet. A defensive
            // hood must not hide a second, still functional ranged weapon.
            if(ranged!=0 && ranged!=c.activeGland)
            {
                var gland=c.anatomy.nodes[ranged];
                c.activeGland=ranged;
                ConnectGland(c,gland.program);
                c.reserve=gland.fill;
                (c.accumulator,c.lastDrop)=c.outlets[ranged];
            }
            else if(c.effects.glands.Count==0 && c.effects.explosive==0)
            {
                c.activeGland=0;c.substance=0;c.reserve=0;
            }
            c.hurt=false;
            return;
        }
        Discharge(c,dt,death,null);
    }

    void Discharge(Creature c,float dt,bool death,GrowthBody.Node gland)
    {
        if(c.substance==0 || c.substance>=registry.n || shooter==null) return;
        var mode=c.emission;
        if(c.effects?.hasGland==true && c.effects.gland==0)return;
        if(c.morale.fleeing && mode is (Emission.Jet or Emission.Projectile or Emission.Touch)) return;
        if(death!=(mode==Emission.Death)) return;
        c.reserve=Mathf.Min(gland?.capacity??12,c.reserve+dt*config.refill);
        if(gland!=null)gland.fill=c.reserve;
        c.accumulator=Mathf.Min(12,c.accumulator+(gland!=null?dt*config.rate:Accumulation(c,dt)));
        if(death) c.accumulator=c.reserve;
        if(c.reserve<1 || c.accumulator<1) return;
        if(gland?.program is "SpitFan" or "PitchMaw" or "SmokeHood")
        {
            BurstGland(c,gland);
            return;
        }
        var foe=c.target;
        var origin=c.body.Bounds.center;
        if(gland!=null && c.body.Actor && c.body.Actor.Surfaces.TryGetValue(gland.id,out var surface) && surface)
            origin=surface.transform.TransformPoint(gland.bounds.center);
        var to=foe==null ? Vector3.zero : foe.Bounds.center-origin;
        if(mode is Emission.Touch or Emission.Jet or Emission.Projectile &&
            (foe==null || !Clear(origin,foe.Bounds.center))) return;
        if(mode==Emission.Trail && (c.lastDrop-c.position).sqrMagnitude<vs*vs ||
            mode==Emission.Wound && !c.hurt ||
            mode==Emission.Pulse && c.accumulator<5 ||
            mode is Emission.Jet or Emission.Projectile && !c.visible) return;
        if(mode==Emission.Touch)
        {
            if(to.magnitude>foe.radius+c.body.radius+vs*(gland?.program=="Ray"?5:1)) return;
            if(gland?.program is "Electric" or "Ray")
                foe.life.Hit(new ActorHit(gland.program=="Ray"?10:6,DamageType.Electric,"Разряд",foe.Bounds.ClosestPoint(origin)));
            else foe.life.ApplyMaterial(c.substance,.3f,registry.surfaces,origin);
            c.reserve--;if(gland!=null)gland.fill=c.reserve; c.accumulator--;return;
        }
        int count=mode is Emission.Pulse or Emission.Death or Emission.Wound ?
            Mathf.FloorToInt(Mathf.Min(c.reserve,c.accumulator)) : 1;
        bool special=mode is Emission.Jet or Emission.Projectile or Emission.Pulse;
        c.hurt=false;
        for(int i=0;i<count;i++)
        {
            Vector3 direction=Quaternion.Euler(0,360f*i/count,0)*Vector3.forward;
            if(mode==Emission.Trail && c.body.Actor) direction=-c.body.Actor.transform.forward;
            if(mode is Emission.Jet or Emission.Projectile) direction=to.normalized;
            Vector3 cell=(origin+direction*(gland==null?c.body.radius+vs:vs))/vs;
            var q=Vector3Int.FloorToInt(cell);
            if(!world.In(q.x,q.y,q.z) || !Loaded(cell*vs) || BodyManager.IsBodyCell(q.x,q.y,q.z)) continue;
            float speed=mode switch { Emission.Jet=>28,Emission.Projectile=>60,Emission.Trail=>0,_=>6 };
            if(!shooter.Emit(cell,c.substance,direction*speed,special)) continue;
            if(gland?.program=="Squid")c.life.AddImpulse(-direction*2.7f);
            if(gland?.program=="Jet")c.life.AddImpulse(-direction*.45f);
            if(i==0 && mode!=Emission.Trail) world.sound?.EmissionSound(c.position,c.substance);
            c.reserve--;if(gland!=null)gland.fill=c.reserve;c.accumulator--;c.lastDrop=c.position;emitted++;
        }
    }

    void BurstGland(Creature c,GrowthBody.Node gland)
    {
        bool smoke=gland.program=="SmokeHood",pitch=gland.program=="PitchMaw";
        int cost=smoke?4:3;
        if(c.reserve<cost || c.accumulator<cost)return;
        var foe=c.target;
        if(smoke ? !c.hurt : !c.visible || foe==null || foe.life.Dead)return;
        var center=c.body.Bounds.center;
        var origin=center;
        var actor=c.body.Actor;
        if(actor)
        {
            if(!actor.Surfaces.TryGetValue(gland.id,out var surface) || !surface)return;
            var nozzle=gland.bounds.center;
            if(smoke)nozzle.y=gland.bounds.max.y;
            else
            {
                var bounds=gland.bounds;
                nozzle.z=bounds.max.z;
                nozzle.y=bounds.max.y-bounds.size.y*(pitch?.21f:.23f);
                if(!pitch)nozzle.x+=gland.side*bounds.extents.x*.6f;
            }
            origin=surface.transform.TransformPoint(nozzle);
            if(!smoke && Vector3.Dot(surface.transform.forward,foe.Bounds.center-origin)<=0)return;
        }
        if(!Clear(center,origin,true))return;
        int released=0;
        if(smoke)
        {
            int doses=Mathf.FloorToInt(Mathf.Min(c.reserve,c.accumulator));
            for(int i=0;i<doses;i++)
            {
                var dir=Quaternion.Euler(0,360f*i/doses,0)*Vector3.forward;
                var at=origin+dir*(c.body.radius+vs)+Vector3.up*((i&1)*vs);
                if(Clear(origin,at,true) && shooter.Emit(at/vs,c.substance,default,false))released++;
            }
        }
        else
        {
            // Put the droplet outside its own sac. Check the entire line,
            // including the short segment from the chest to the muzzle.
            var target=foe.Bounds.center;
            var direction=(target-origin).normalized;
            var muzzle=origin+direction*(actor?vs:c.body.radius+vs);
            if(Vector3.Dot(target-muzzle,direction)<=0 || !Clear(origin,target,true))return;
            // A second mutation can cover the nozzle. Don't spend a shot
            // inside a folded limb even when the target itself is visible.
            if(actor && (OwnTissue(muzzle) || OwnTissue(muzzle+direction*vs)))return;
            bool OwnTissue(Vector3 point)=>(c.life.tissue?.Part(point)??actor.grown?.Part(point)??0)!=0;
            byte fire=pitch?GlandMaterial("Fire"):(byte)0;
            if(pitch && fire==0)return;
            released=shooter.Spit(muzzle/vs,(target-muzzle)/vs,c.substance,fire);
        }
        if(released==0)return;
        c.accumulator-=released;
        c.reserve-=released;
        gland.fill=c.reserve;
        c.lastDrop=c.position;
        emitted+=released;
        world.sound?.EmissionSound(origin,c.substance);
    }
}

public partial class Shooter
{
    // EmitSubstance creates gas and fire cells immediately. For the pitch
    // burst the spark has to travel with the oil and hit the same obstacle.
    internal int Spit(Vector3 origin,Vector3 offset,byte material,byte fire)
    {
        const float speed=64;
        float time=offset.magnitude/speed;
        if(time<=0 || time>1)return 0;
        var velocity=offset/time+Vector3.up*(fp.gravity*.5f*time);
        int count=0;
        for(int i=0;i<3;i++)
        {
            bool spark=fire!=0 && i==2;
            byte id=spark?fire:material;
            float yaw=fire==0?(i-1)*8:spark?0:i==0?-1:1;
            var v=Quaternion.Euler(0,yaw,0)*velocity;
            if(!fp.TryAddTrail(origin,id,v,bounce:0))break;
            fp.IlluminateLast(ShotAppearance.Neon(library.materials[id].color,new Color(.72f,.28f,1)),contact:true);
            count++;
        }
        return count;
    }
}
