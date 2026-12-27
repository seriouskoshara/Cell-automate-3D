using UnityEngine;

// Runtime command for an explicit joint separation. It never rolls a hit,
// applies HP damage, generates loot or initiates a division.
public static class ResidentLimbs
{
    public enum Joint
    {
        LeftHip=1, RightHip=2, LeftShoulder=3, RightShoulder=4,
        LeftKnee=6, RightKnee=7, LeftAnkle=8, RightAnkle=9,
        LeftElbow=10, RightElbow=11, LeftWrist=12, RightWrist=13
    }

    internal static int Mask(Joint joint)
    {
        int id=(int)joint;
        return id switch {
            1 or 2 => (1<<id)|(1<<(id+5))|(1<<(id+7)),
            3 or 4 => (1<<id)|(1<<(id+7))|(1<<(id+9)),
            6 or 7 or 10 or 11 => (1<<id)|(1<<(id+2)),
            8 or 9 or 12 or 13 => 1<<id,
            _=>0
        };
    }

    internal static void Apply(BlockModel model,int missing)
    {
        if(missing==0)return;
        model.blocks.RemoveAll(b=>(missing&(1<<b.partId))!=0);
        foreach(var socket in model.attachments)
            if((missing&(1<<socket.partId))!=0)socket.mounted=null;
    }

    // The returned model owns its palette. Release it via ResidentModel.Release.
    public static bool Detach(WorldController world,int actorId,Joint joint,out BlockModel fragment)
    {
        fragment=null;
        if(!world || world.Population is not VillagePopulation people)return false;
        var c=people.active.Find(a=>a.id==actorId);
        return people.Detach(c,joint,out fragment);
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal int missing;
        internal bool CanGrip=>(missing&(1<<13))==0;
    }

    internal bool Detach(Creature c,ResidentLimbs.Joint joint,out BlockModel fragment)
    {
        fragment=null;
        int mask=ResidentLimbs.Mask(joint);
        if(c==null || !c.Person || !c.Alive || c.growing>0 || !c.dressed || c.body==null ||
            !c.body.Actor || (mask&~c.missing)==0)return false;
        var visible=c.body.Actor.model;
        if(!visible.blocks.Exists(b=>(mask&(1<<b.partId))!=0))return false;
        fragment=Object.Instantiate(visible);
        fragment.library=Object.Instantiate(visible.library);
        fragment.name=visible.name+" · "+joint;
        fragment.blocks.RemoveAll(b=>(mask&(1<<b.partId))==0);
        fragment.attachments.Clear();
        fragment.rig.enabled=false;
        c.missing|=mask;
        ResidentLimbs.Apply(c.dressed,c.missing);
        if(!c.CanGrip)
        {
            c.body.BreakStrike();
            if(c.rifle!=null)
            {
                c.rifle.position=c.position;
                c.rifle.holder=0;
                c.rifle.reload=0;
                c.rifle=null;
                Stats(c);
            }
            if(c.tool!=null){DropTool(c);return true;}
        }
        ChangeModel(c);
        return true;
    }
}
