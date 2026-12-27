using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    static float Windup(Creature c,List<StatStep> steps=null)
    {
        if(c.tool==null) return CreatureProfile.ContactTime(c.kind,c.attackDelay,steps);
        return StatValue.Start(Stat.Windup,c.Gear.windup,steps,StatSource.Equipment,(int)c.Weapon)
            .Trait(Mutation.Reflex,c.Level(Mutation.Reflex),.25f,StatOp.DivideByRate).value;
    }

    static float Push(Creature c,List<StatStep> steps=null)
    {
        var force=StatValue.Start(Stat.Push,CreatureProfile.Push,steps);
        if(c.tool!=null) force=force.Apply(StatSource.Equipment,StatOp.Set,c.Gear.push,(int)c.Weapon);
        return force.Apply(StatSource.Body,StatOp.Multiply,c.mass,(int)Stat.Mass).value;
    }

    static float StrikeDot(Creature c)=>c.tool==null?CreatureProfile.StrikeDot:
        Mathf.Cos(.5f*c.Gear.arc*Mathf.Deg2Rad);

    bool CanReach(Creature c,PlayerController target)
    {
        var body=c.body;
        var weapon=c.Gear;
        float gap=Flat(target.pos-body.pos).magnitude-target.radius-body.radius;
        if(gap>weapon.reach || gap<weapon.inner-.05f) return false;
        var origin=body.Bounds.center;
        if(origin.y<target.pos.y || origin.y>target.pos.y+target.height) return false;
        var point=target.Bounds.ClosestPoint(origin);
        return Clear(origin,point);
    }

    int WoodInWay(Creature c,Vector3 direction)
    {
        if(c.Weapon!=ToolKind.Axe || direction.sqrMagnitude<.0001f) return -1;
        var origin=c.body.Bounds.center;
        var end=origin+direction.normalized*(c.body.radius+c.Gear.reach);
        if(Clear(origin,end,out int cell) || cell<0 || !registry.woody[world.g[cell]]) return -1;
        return cell;
    }

    Vector3? ChopDestination(Creature c)
    {
        if(c.Weapon!=ToolKind.Axe || c.memory<=0 || c.body.Striking || c.cooldown>0) return null;
        var dir=Flat(c.lastSeen-c.position);
        if(WoodInWay(c,dir)<0) return null;
        return c.lastSeen;
    }

    void HitLandscape(Creature c)
    {
        var heading=c.body.StrikeHeading;
        int cell=WoodInWay(c,heading);
        if(cell>=0)
        {
            ops.Clear(cell);
            c.routeDelay=c.think=0;
            world.sound?.Hit(c.body.Bounds.center+heading*c.body.radius,false);
            debug?.Log(c,"Скол дерева • "+cell);
        }
        if(c.Weapon!=ToolKind.Scythe) return;
        var gear=c.Gear;
        float outer=c.body.radius+gear.reach;
        int steps=Mathf.CeilToInt(gear.arc*Mathf.Deg2Rad*outer/vs);
        var basePoint=c.body.pos+Vector3.up*(vs*.5f);
        for(int i=0;i<=steps;i++)
        {
            var dir=Quaternion.AngleAxis(gear.arc*((float)i/steps-.5f),Vector3.up)*heading;
            for(float r=c.body.radius+gear.inner;r<=outer;r+=vs*.5f)
            {
                var point=basePoint+dir*r;
                var p=Vector3Int.FloorToInt(point/vs);
                if(!world.In(p.x,p.y,p.z)) break;
                int index=world.Idx(p.x,p.y,p.z);
                if(!world.chunkLoaded[world.ChunkOf(index)]) break;
                var material=world.g[index];
                if(material==0 || library.materials[material].name!="Grass") continue;
                if(!Clear(basePoint,point)) break;
                ops.Clear(index);
            }
        }
    }

    void HitOpponent(Creature c,PlayerController target,float dt)
    {
        if(target!=hero) world?.sound?.Hit(target.Bounds.center,true);
        if(c.tool==null) c.body.life.surface.Exchange(target.life.surface,registry.surfaces,dt);
        Vector3 direction=(target.pos-c.body.pos).normalized;
        target.life.Hit(new ActorHit(ContactDamage(c),DamageType.Physical,
            c.tool==null?"Атака заражённого":c.Gear.title,target.Bounds.center,direction*Push(c)));
        debug?.Log(c,$"Контакт • {c.Weapon} • {target.life.LastLoss:0.0} HP");
    }
}
