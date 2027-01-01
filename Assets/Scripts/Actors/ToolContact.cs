using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    static float Windup(Creature c,List<StatStep> steps=null)
    {
        if(c.tool==null) return CreatureProfile.ContactTime(c.kind,c.attackDelay,steps);
        var time=StatValue.Start(Stat.Windup,c.Gear.windup,steps,StatSource.Equipment,(int)c.Weapon);
        if(c.ToolGrafted && c.Weapon==ToolKind.Knife)
            time=time.Apply(StatSource.Body,StatOp.Multiply,.65f,(int)Stat.Windup);
        return time.Trait(Mutation.Reflex,c.GlobalLevel(Mutation.Reflex),.25f,StatOp.DivideByRate).value;
    }

    const float MaxGiantPush=22;
    static float Push(Creature c,List<StatStep> steps=null,ActorLife target=null)
    {
        var force=StatValue.Start(Stat.Push,CreatureProfile.Push,steps);
        if(c.tool!=null) force=force.Apply(StatSource.Equipment,StatOp.Set,c.Gear.push,(int)c.Weapon);
        if(c.ToolGrafted)
        {
            float scale=c.Weapon switch
            {
                ToolKind.Fork=>-1.25f,ToolKind.Axe=>2,ToolKind.Rake=>1.6f,ToolKind.Scythe=>1.5f,_=>1
            };
            if(scale!=1)force=force.Apply(StatSource.Body,StatOp.Multiply,scale,(int)Stat.Push);
        }
        // Увеличение массы в восемь раз удваивает толчок. Материал,
        // комплекция и повреждения остаются в массе атакующего ровно один раз.
        force=force.Apply(StatSource.Body,StatOp.Multiply,c.mass/(c.effects?.volumeScale??1),(int)Stat.Mass);
        bool giant=c.sizeFactor>1;
        if(giant)force=force.Apply(StatSource.Body,StatOp.Multiply,c.sizeFactor,(int)Stat.Height);
        if(target!=null && target.bodyMass!=1)
            force=force.Apply(StatSource.Target,StatOp.Multiply,1/Mathf.Max(.5f,target.bodyMass),(int)Stat.Mass);
        if(giant && Mathf.Abs(force.value)>MaxGiantPush)
            force=force.Apply(StatSource.Common,force.value>0?StatOp.AtMost:StatOp.AtLeast,Mathf.Sign(force.value)*MaxGiantPush);
        return force.value;
    }

    static Vector3 ContactImpulse(Creature c,Vector3 direction,ActorLife target=null)
    {
        float push=Push(c,target:target);
        if(c.ToolGrafted)
        {
            // Apply one contact impulse so armour and bracing also block the special attack.
            if(c.Weapon==ToolKind.Shovel)direction=(Flat(direction)+Vector3.up).normalized;
            if(c.Weapon==ToolKind.Scythe)direction=Vector3.Cross(Vector3.up,direction).normalized;
        }
        else if(c.sizeFactor>1 && push>0)
        {
            // Часть того же толчка направлена вверх. Не запускаем цель
            // со скоростью выше порога урона при посадке на исходной высоте.
            float lift=Mathf.Min(.6f,10/push);
            direction=Flat(direction).normalized*Mathf.Sqrt(1-lift*lift)+Vector3.up*lift;
        }
        return direction*push;
    }

    static float StrikeDot(Creature c)=>c.tool==null?CreatureProfile.StrikeDot:
        Mathf.Cos(.5f*c.Gear.arc*Mathf.Deg2Rad);

    bool CanReach(Creature c,PlayerController target,Vector3? aim=null)
    {
        var body=c.body;
        var weapon=c.Gear;
        float gap=Flat(target.pos-body.pos).magnitude-target.radius-body.radius;
        if(gap>weapon.reach+c.extraReach || gap<weapon.inner-.05f) return false;
        var origin=body.Bounds.center;
        if(aim.HasValue)origin.y=aim.Value.y;
        if(origin.y<target.pos.y || origin.y>target.pos.y+target.height) return false;
        var point=target.Bounds.ClosestPoint(origin);
        return Clear(origin,point);
    }

    static bool CanChop(Creature c) => c.Person && c.CanGrip && c.Weapon==ToolKind.Axe &&
        c.memory>0 && c.tactics.action==Intent.Idle && !c.tactics.reserve &&
        c.intent is Intent.Pursue or Intent.Intercept or Intent.Investigate or Intent.Flank or Intent.Chop;

    Vector3? ChopDestination(Creature c)
    {
        if(!CanChop(c) || c.passage.action!=Intent.Chop || c.body.Striking || c.cooldown>0) return null;
        var face=c.passage;
        Vector3? target=null;
        float reach=c.body.radius+c.Gear.reach;
        for(int i=0;i<Width(c);i++)
        {
            var p=Front(face.from,face.axis,Width(c),i);
            var column=Floor(c,p);
            if(!column.wood || column.rise<=0) continue;
            var point=((Vector3)p+Vector3.one*.5f)*vs;
            float distance=Flat(point-c.position).magnitude;
            if(distance>reach) continue;
            target=point;
            reach=distance;
        }
        return target;
    }

    // Удар сверху срезает только доски первой грани в секторе топора.
    // На каждом контакте заново проверяем состав, подход и место за стеной.
    void CutPassage(Creature c)
    {
        var face=c.cut;
        if(face.action!=Intent.Chop || !CanChop(c) ||
            (c.body.pos-CellCenter(c,face.from)).sqrMagnitude>vs*vs*1.5f) return;
        ResetSurvey();
        if(!Level(c,face.from) ||
            !Traverse(c,face.from,face.axis,MaxRise(c),out _,out var action,out _) || action!=Intent.Chop) return;
        var b=c.body;
        float dot=StrikeDot(c);
        int width=Width(c),height=Mathf.CeilToInt(b.height/vs);
        int removed=0;
        for(int i=0;i<width;i++)
        {
            var p=Front(face.from,face.axis,width,i);
            var d=Flat(((Vector3)p+Vector3.one*.5f)*vs-b.pos);
            if(d.magnitude>b.radius+c.Gear.reach || Vector3.Dot(d.normalized,b.StrikeHeading)<dot) continue;
            for(int y=height-1;y>=0;y--)
            {
                int cell=world.Idx(p.x,p.y+y,p.z);
                if(!registry.woody[world.g[cell]] || !registry.BlocksActor(world.g[cell],world.state[cell])) continue;
                ops.Clear(cell);
                removed++;
            }
        }
        if(removed==0) return;
        c.retry=c.routeDelay=c.think=0;
        world.sound?.Hit(b.Bounds.center+b.StrikeHeading*b.radius,false);
        debug?.Log(c,"Прорубает проход • клеток дерева "+removed);
    }

    void HitLandscape(Creature c)
    {
        var heading=c.body.StrikeHeading;
        if(c.Weapon==ToolKind.Axe) CutPassage(c);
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
        if(c.tool==null) c.body.life.surface.Exchange(target.life.surface,registry.surfaces,dt,c.body,target);
        Vector3 direction=(target.pos-c.body.pos).normalized;
        float before=target.life.HP;
        // A grasp closes on the target instead of launching it away first.
        bool grasp=c.tool==null && c.effects?.pull>0 && c.anatomy!=null &&
            c.anatomy.nodes.TryGetValue(c.effects.attacker,out var tip) && tip.program is "MawTail" or "LashArms";
        var point=c.body.StrikePoint is Vector3 strike?target.Bounds.ClosestPoint(strike):target.Bounds.center;
        var contact=c.Weapon switch
        {
            ToolKind.Knife or ToolKind.Fork=>ActorHit.Contact.Thrust,
            ToolKind.Scythe=>ActorHit.Contact.Sweep,
            ToolKind.Axe when !c.ToolGrafted=>ActorHit.Contact.Chop,
            ToolKind.Shovel or ToolKind.Axe=>ActorHit.Contact.Blunt,
            _=>ActorHit.Contact.Default
        };
        target.life.Hit(new ActorHit(ContactDamage(c),DamageType.Physical,
            c.tool==null?"Атака заражённого":c.Gear.title,point,grasp?default:ContactImpulse(c,direction,target.life),
            contact:contact));
        if(c.effects is GrowthEffects fx && c.tool==null && target.life.HP<before)
        {
            float food=(before-target.life.HP)*Mathf.Min(.65f,fx.drain*(1+fx.digestion));
            if(food>0)c.life.Heal(food);
            if(!target.life.Dead && fx.venom>0)
                target.life.Hit(new ActorHit(fx.venom,DamageType.Chemical,"Яд",target.Bounds.center));
            target.life.AddImpulse(target.life.ExternalImpulse(direction*(fx.stun-fx.pull)*3));
        }
        debug?.Log(c,$"Контакт • {c.Weapon} • {target.life.LastLoss:0.0} HP");
    }
}
