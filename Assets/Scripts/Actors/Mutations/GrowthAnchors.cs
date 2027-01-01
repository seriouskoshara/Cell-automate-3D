using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;
using Cell=UnityEngine.Vector3Int;

internal sealed partial class GrowthRun
{
    // Both sockets are ordinary, severable growth. No world reference enters replay.
    void AnchorSpines()
    {
        bool hook=id=="WallHook";
        var n=New(target.id,origin,recipe.title,GrowthKind.Spike);
        V side=V.Cross(outward,Mathf.Abs(outward.y)>.9f?V.forward:V.up).normalized;
        V hub=origin+outward*(hook?9:5)*size;
        int t=Tube(n.id,origin,hub,3*size,2.4f*size,GrowthBody.Tendon,GrowthBody.Bone);
        for(int i=-1;i<=1;i++)
        {
            V ray=hook?side*i:Quaternion.AngleAxis(i*120,outward)*side;
            V point=hub+(outward*(hook?7:4)+ray*5+V.down*(hook?2:6))*size;
            Tube(n.id,hub,point,2*size,.8f*size,GrowthBody.Horn,GrowthBody.Bone,t,
                bend:(hook?V.up*4:ray*2)*size);
            if(hook)Tube(n.id,point,point-(outward*3+V.up*4)*size,1.3f*size,.45f*size,
                GrowthBody.Enamel,0,t+10);
        }
    }
}

internal sealed partial class VillagePopulation
{
    readonly List<Creature> rooted=new();

    internal struct AnchorState
    {
        // Store a world cell, never a slot in the sliding window.
        internal Cell cell;
        internal byte material;
        internal int node;
        internal V origin,contact,normal,aim;
        internal bool wall,fired;
        internal float elapsed;
        internal bool Active=>node!=0;
        internal float Windup=>wall?.78f:.94f;
        internal float Progress=>Mathf.Clamp01(elapsed/Windup);
        internal float Recovery=>Mathf.Clamp01((elapsed-Windup)/.28f);
    }

    internal sealed partial class Creature
    {
        internal AnchorState anchor;
        internal float anchorDelay;
        internal List<Creature> anchorGroup;

        internal void Unroot()
        {
            if(!anchor.Active)return;
            anchorGroup.Remove(this);
            anchorGroup=null;
            life.braced=false;
            anchor=default;
            anchorDelay=Mathf.Max(anchorDelay,1.2f);
        }
    }

    bool AnchorMaterial(Cell p,bool wall,out byte material)
    {
        material=0;
        if(!world.In(p.x,p.y,p.z))return false;
        int i=world.Idx(p.x,p.y,p.z);
        if(!world.chunkLoaded[world.ChunkOf(i)])return false;
        material=world.g[i];
        return material!=0 && registry.BlocksActor(material,world.state[i]) &&
            (!wall || registry.kind[material]==MatKind.Solid || registry.woody[material]);
    }

    // Spikes travel along one connected, exposed floor. A trench or a newly
    // closed door breaks the line. Recheck at impact, not on every frame.
    bool AnchorPath(in AnchorState a)
    {
        V offset=a.normal*(vs*.12f);
        if(!Clear(a.contact+offset,a.aim+offset))return false;
        if(a.wall)return true;
        V ray=(a.aim-a.contact)/vs;
        int steps=Mathf.CeilToInt(ray.magnitude*2);
        Cell previous=a.cell;
        for(int i=1;i<=steps;i++)
        {
            var p=a.cell+Cell.RoundToInt(ray*((float)i/steps));
            if(p==previous)continue;
            if(!AnchorMaterial(p,false,out _))return false;
            if(p.x!=previous.x && p.z!=previous.z &&
                !AnchorMaterial(new Cell(p.x,p.y,previous.z),false,out _) &&
                !AnchorMaterial(new Cell(previous.x,p.y,p.z),false,out _))return false;
            previous=p;
        }
        return true;
    }

    string SurfaceAffinity(Creature c)
    {
        if(c.Person && c.tool!=null && !c.ToolGrafted)return "ToolGraft";
        if(world==null || !c.body.Grounded)return null;
        var a=new AnchorState{wall=true};
        if(!(c.effects?.wallNode>0) && FindAnchorWall(c.body,ref a,false))return "WallHook";
        var floor=Cell.FloorToInt(c.body.pos/vs-V.up*.15f);
        return !(c.effects?.groundNode>0) && AnchorMaterial(floor,false,out _)?"GroundSpur":null;
    }

    bool FindAnchorWall(PlayerController body,ref AnchorState a,bool aiming)
    {
        V center=body.Bounds.center;
        for(int i=0;i<4;i++)
        {
            V dir=i switch {0=>V.right,1=>V.left,2=>V.forward,_=>V.back};
            for(int j=0;j<3;j++)
            {
                a.cell=Cell.FloorToInt((center+dir*(body.radius+vs*(j+.1f)))/vs);
                if(!AnchorMaterial(a.cell,true,out a.material))continue;
                a.normal=-dir;
                a.contact=((V)a.cell+(V.one-dir)*.5f)*vs;
                if(Clear(center,a.contact+a.normal*(vs*.12f)) && (!aiming || AnchorPath(a)))return true;
                break;
            }
        }
        return false;
    }

    bool TryAnchor(Creature c,PlayerController foe,bool wall)
    {
        var body=c.body;
        int node=wall?c.effects.wallNode:c.effects.groundNode;
        if(node==0 || !AnchorAlive(c,node))return false;
        var a=new AnchorState{wall=wall,node=node,origin=body.pos,aim=wall?foe.Bounds.center:foe.pos};
        if(!wall)
        {
            a.cell=Cell.FloorToInt(body.pos/vs-V.up*.15f);
            a.normal=V.up;
            if(!AnchorMaterial(a.cell,false,out a.material))return false;
            a.contact=((V)a.cell+new V(.5f,1,.5f))*vs;
            if(Mathf.Abs(a.aim.y-a.contact.y)>vs*.6f)return false;
            a.aim.y=a.contact.y;
            if(!AnchorPath(a))return false;
        }
        else if(!FindAnchorWall(body,ref a,true))return false;
        c.anchor=a;
        c.anchorGroup=rooted;
        rooted.Add(c);
        c.life.braced=true;
        c.drive=default;
        c.cut=default;
        world.sound?.MutationAt(a.contact,false);
        debug?.Log(c,wall?"Врастание в стену • гарпун":"Врастание в землю • гряда шипов");
        return true;
    }

    static bool AnchorAlive(Creature c,int node)=>c.anatomy!=null && c.anatomy.Usable(node) &&
        c.life.tissue?.Linked(node)!=false;

    void AnchorStrike(in AnchorState a)
    {
        V ray=a.aim-a.contact;
        float length2=ray.sqrMagnitude;
        if(length2<.001f)return;
        foreach(var foe in opponents)
        {
            if(foe.life.Dead)continue;
            V delta=(a.wall?foe.Bounds.center:foe.pos)-a.contact;
            float t=Mathf.Clamp01(V.Dot(delta,ray)/length2);
            V point=a.contact+ray*t;
            float radius=foe.radius+vs*(a.wall?.6f:1.15f);
            if(Flat(delta-ray*t).sqrMagnitude>radius*radius)continue;
            if(a.wall)
            {
                if(point.y<foe.pos.y || point.y>foe.pos.y+foe.height)continue;
            }
            else if(Mathf.Abs(foe.pos.y-point.y)>vs*1.6f)continue;
            V hit=foe.Bounds.ClosestPoint(point);
            if(!Clear(point+a.normal*(.12f*vs),hit+V.up*(vs*.08f)))continue;
            V impulse=a.wall?-ray.normalized*7:V.up*4+ray.normalized*2;
            foe.life.Hit(new ActorHit(a.wall?14:11,DamageType.Physical,
                a.wall?"Стеновой гарпун":"Гряда шипов",hit,impulse));
        }
        // A wooden anchor tears out with the barb, stone holds.
        if(a.wall && registry.woody[a.material])ops.Clear(world.Idx(a.cell.x,a.cell.y,a.cell.z));
        world.sound?.Hit(a.aim,false);
    }

    bool AdvanceAnchor(Creature c,float dt)
    {
        ref var a=ref c.anchor;
        if(!a.Active)return false;
        a.elapsed+=dt;
        if(a.Recovery>=1 || !AnchorAlive(c,a.node) || (c.body.pos-a.origin).sqrMagnitude>vs*vs*2.25f ||
            (a.wall?c.effects?.wallNode:c.effects?.groundNode)!=a.node ||
            !a.fired && (!AnchorMaterial(a.cell,a.wall,out byte current) || current!=a.material))
        {
            c.Unroot();
            return false;
        }
        if(!a.fired && a.elapsed>=a.Windup)
        {
            if(!AnchorPath(a)){c.Unroot();return false;}
            a.fired=true;
            c.life.braced=false;
            c.cooldown=Mathf.Max(c.cooldown,1.15f);
            c.anchorDelay=4.5f;
            AnchorStrike(a);
        }
        return true;
    }

    bool AnchorAction(Creature c,PlayerController foe,float range,float dt)
    {
        c.anchorDelay-=dt;
        if(c.morale.fleeing || c.tactics.Withdrawing || c.tactics.reserve || c.jumpAxis!=default ||
            c.body.Striking || c.charge>0 || c.rifle!=null || c.stagger>0 ||
            c.tactics.action is Intent.EscapeMaterial or Intent.Extinguish)
        {
            c.Unroot();
            return false;
        }
        if(!c.anchor.Active)
        {
            if(c.anchorDelay>0 || c.cooldown>0 || foe==null || foe.life.Dead || !c.visible ||
                c.decision.delay>0 || range<vs*7 || range>vs*26 || !c.body.Grounded)return false;
            c.anchorDelay=.42f+.019f*(c.id%7);
            if(!TryAnchor(c,foe,true) && !TryAnchor(c,foe,false))return false;
        }
        c.intent=Intent.Strike;
        c.goal=c.position;
        c.facing=Flat(c.anchor.aim-c.position).normalized;
        CancelAim(c);
        c.body.Face(c.facing,dt,430);
        c.body.Step(dt,0,vs,0,0,false);
        AdvanceAnchor(c,Mathf.Min(.1f,dt));
        return true;
    }
}
