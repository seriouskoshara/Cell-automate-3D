using System.Collections.Generic;
using UnityEngine;

internal sealed partial class VillagePopulation
{
    readonly HashSet<Creature> dressedPeople=new();

    internal sealed partial class Creature
    {
        internal float seated;
        internal bool AtTable=>meeting!=null && !meeting.pier && seat>=0 && seat<4 &&
            !visible && memory<=0 && growing<=0 && (position-spawn).sqrMagnitude<.09f;
    }

    void Pose(Creature c,float dt,bool wake=false)
    {
        var actor=c.body.Actor;
        if(!actor || c.resident==null || !actor.UsesRig) return;
        bool near=c.AtTable && !c.body.Striking;
        bool sit=false;
        if(near)
        {
            var site=c.meeting;
            int side=(c.seat&1)==0?-1:1;
            var plank=site.seats[c.seat]+site.along*(side*(VillagePlan.StreetPlace.BodyRadius+1))+
                Vector3Int.up*(VillagePlan.StreetPlace.BenchHeight-1);
            sit=world.In(plank.x,plank.y,plank.z) && registry.woody[world.g[world.Idx(plank.x,plank.y,plank.z)]];
            c.facing=(Vector3)site.along*(-side);
            actor.transform.forward=c.facing;
        }
        float target=sit?1:0;
        c.seated=wake?target:Mathf.MoveTowards(c.seated,target,dt*(sit?3:6));
        float lean=(c.resident.age>=60?8:0)+(c.root%3==2?4:0);
        actor.ResidentPose(lean,c.seated,VillagePlan.StreetPlace.BenchHeight*vs,2.65f*vs);
    }

    internal BlockModel FacingModel(Creature c)
    {
        if(!c.Person || c.resident==null)return Shape(c.kind);
        if(c.dressed && c.dressedTool==c.Weapon)return c.dressed;
        var original=Shape(c.kind);
        if(!c.dressed)
        {
            var look=c.resident.look;
            // Standalone actors can receive tools before a census exists.
            if(!c.resident.hasLook)look.build=(ResidentLook.Build)(c.root%3+(c.resident.woman?3:0));
            c.dressed=ResidentModel.Create(look,c.morph,original);
            ResidentLimbs.Apply(c.dressed,c.missing);
            c.dressed.name=c.name+" · "+look.build;
            c.resizing=false;
            if(c.shape!=null)c.shape.Built(c.shape.Revision);
            dressedPeople.Add(c);
        }
        // Swapping a tool must not apply a queued resize under a low ceiling.
        if(c.dressed.rig.MainPoint(c.dressed) is BlockModel.Attachment grip)
        {
            var source=original ? original.rig?.MainPoint(original) : null;
            grip.mounted=!c.CanGrip ? null : c.tool!=null ? ToolModel(c.tool.kind) : source?.mounted;
            grip.socketName=c.tool!=null ? "Хват" : source?.socketName;
            grip.socketKey=c.tool!=null ? "handle" : source?.socketKey;
        }
        c.dressedTool=c.Weapon;
        return c.dressed;
    }

    void ReleaseLook(Creature c)
    {
        if(!dressedPeople.Remove(c))return;
        ResidentModel.Release(c.dressed);
        c.dressed=null;
    }

    void ReleaseLooks()
    {
        foreach(var c in dressedPeople)
        {
            ResidentModel.Release(c.dressed);
            c.dressed=null;
        }
        dressedPeople.Clear();
    }
}
