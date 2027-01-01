using UnityEngine;

internal sealed partial class VillagePopulation
{
    // Urgent actions own the movement step, so an already prepared shot,
    // a ram or an earlier melee wind-up cannot go off during extinguishing.
    bool ReactToMaterial(Creature c,float dt)
    {
        var t=c.life.tissue;
        ref var plan=ref c.tactics;
        bool avoiding=plan.action is Intent.EscapeMaterial or Intent.Extinguish;
        if(t!=null)t.smother=false;
        if(t==null || !t.touchingHazard && t.reaction.burning==0)
        {
            if(avoiding)EndAction(c);
            return false;
        }
        if(!avoiding)
        {
            c.body.BreakStrike();
            CancelAim(c);
            c.charge=0;c.diving=false;
            c.jumpAxis=c.drive=default;
            c.cut=default;
            c.decision=default;
            c.Mark(t.reaction.burning>0?"Загорелся":"Опасный контакт");
        }
        if(t.touchingHazard)
        {
            if(plan.action!=Intent.EscapeMaterial || (plan.left-=dt)<=0)
                SetAction(c,Intent.EscapeMaterial,MaterialExit(c,t.hazardPoint),.45f);
            return true;
        }
        if(plan.action!=Intent.Extinguish)SetAction(c,Intent.Extinguish,c.position,
            c.Person && c.CanGrip ? .32f : .65f);
        t.smother=(plan.left-=dt)<=0;
        return true;
    }

    // Probe short straight exits only. A puddle is useful if reachable on
    // safe footing. Don't turn towards a river through an obstacle or a pit.
    Vector3 MaterialExit(Creature c,Vector3 source)
    {
        var away=Flat(c.position-source).normalized;
        if(away==default)away=c.facing==default?Vector3.right:-c.facing;
        bool bird=c.profile.CanDive && c.life.tissue.Flying;
        Vector3 best=c.position;
        float score=float.NegativeInfinity;
        for(int i=0;i<8;i++)
        {
            var axis=Quaternion.Euler(0,45*i,0)*away;
            float quality=Vector3.Dot(away,axis);
            for(int step=1;step<=8;step++)
            {
                var point=c.position+axis*(vs*step);
                if(bird?!c.body.Fits(point,vs):!Footing(c,point))break;
                var cell=Vector3Int.FloorToInt(point/vs);
                bool water=false,unsafeCell=false;
                for(int y=0;y<c.body.height/vs && world.In(cell.x,cell.y+y,cell.z);y++)
                {
                    int k=world.Idx(cell.x,cell.y+y,cell.z);
                    byte id=world.g[k];
                    if(id==0)continue;
                    var p=registry.surfaces.profiles[id];
                    if(p.role is SurfaceRole.Fire or SurfaceRole.Heat || p.dps>0)unsafeCell=true;
                    if(p.role==SurfaceRole.Water && world.mass[k]>.2f)water=true;
                }
                if(unsafeCell){quality-=.65f;continue;}
                float value=quality+step*.12f+(water?1.6f:0);
                if(value>score){best=point;score=value;}
            }
        }
        return best;
    }

    void AvoidMaterial(Creature c,float dt)
    {
        var b=c.body;
        c.intent=c.tactics.action;
        c.goal=c.tactics.point;
        bool stop=c.intent==Intent.Extinguish;
        var delta=Flat(c.goal-c.position);
        if(c.profile.CanDive && c.life.tissue?.Flying==true)
        {
            b.Fly(b.pos+Vector3.ClampMagnitude(delta,c.speed*Mathf.Min(dt,.05f)),vs,dt);
            return;
        }
        b.walkSpeed=WalkSpeed(c);
        if(stop)
        {
            c.drive=default;
            b.Step(dt,0,vs,0,0,false,crouch:c.Person);
            return;
        }
        var dir=Vector3.ClampMagnitude(delta/Mathf.Max(.01f,b.walkSpeed*dt),1);
        AnimalMotion(c,ref dir,dt);
    }
}
