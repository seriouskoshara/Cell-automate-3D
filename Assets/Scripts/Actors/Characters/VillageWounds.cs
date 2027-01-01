using UnityEngine;

internal sealed partial class VillagePopulation
{
    readonly TissueBody.Visuals woundMeshes=new(growthWorkers);

    internal sealed partial class Creature
    {
        internal BodyScars scars;
        internal double woundMarkerUntil;
        internal bool legacyDamage;
        internal int gripHand=13;
        internal bool refreshGrip;
        internal string BodyStatus
        {
            get
            {
                if(life.Dead)return "Погиб";
                if(life.tissue is not TissueBody t)return Wounded?"Ранен":"Цел";
                if(t.Assembling)return "Формируется";
                if(!Person)return $"Опоры {motor?.supports??t.Feet}   ·   "+(CanStrike?"Может атаковать":"Без атаки");
                string move=motor?.Gait??(LegPace<=0?"Обездвижен":!t.CanWalk?"Ползёт":"Ходьба");
                return $"Хват {t.Hands}   ·   {move}";
            }
        }
        internal float storedPace=1;
        internal bool Wounded=>scars?.Count>0;
    }

    void BindWounds(Creature c,PlayerController body,bool distant=false)
    {
        var actor=body.Actor;
        if(!actor || c.legacyDamage || config?.voxelDamage!=true || !actor.model.residentGrid)return;
        var grid=TissueBody.Create(actor.model,c.Person,c.scars??=new BodyScars(),actor,c.anatomy,c.growing>0);
        if(grid==null){c.life.BindTissue(null);return;}
        actor.tissue=grid;
        c.life.BindTissue(grid);
        grid.onResolved=(damage,hit)=>ApplyWounds(c,damage,hit,distant);
        if(!distant)grid.onCoating=t=>woundMeshes.Schedule(t);
        if(grid.Alive && !c.Person && !grid.Flying)c.diving=false;
        if(c.anatomy!=null)
        {
            if(c.Wounded || grid.lostParts.Count!=0 || c.motor?.Matches(c.anatomy)!=true || !c.motor.Fits(grid))
                c.motor=GrowthMotor.Reassess(c.anatomy,c.motor,tissue:grid);
            actor.growthMotor=c.motor;
        }
        c.gripHand=c.motor!=null && grid.CanHold(c.motor.hand)?c.motor.hand:grid.Hand;
        c.refreshGrip=false;
        if(!distant && (c.Wounded || c.scars.Coated || grid.lostParts.Count!=0))grid.RefreshAll();
        if(c.anatomy!=null)c.RefreshEffects(vs);
        c.storedPace=c.LegPace;
        if(grid.Alive && c.Person && c.motor==null && !grid.CanWalk)body.height=Mathf.Min(body.height,4.5f*vs);
        grid.fragments.Clear();grid.lostParts.Clear();
        if(!grid.Alive && !c.life.Dead)c.life.CheckBody();
    }

    void ApplyWounds(Creature c,TissueBody t,ActorHit hit,bool distant)
    {
        var actor=t.actor;
        if(!actor || actor.tissue!=t)return;
        if(t.Alive && t.channel.cells>0)c.woundMarkerUntil=dangerTime+.6;
        if(!distant)shooter?.Shots?.TissueBlood(t,hit,vs);
        bool lostGrip=c.Person && c.gripHand!=0 && !t.CanHold(c.gripHand);
        bool hasDebris=t.lostParts.Count!=0 || t.fragments.Count!=0;
        if(hasDebris)
        {
            System.Collections.Generic.HashSet<int> autonomous=null;
            foreach(int id in t.lostParts)
            {
                // Before the first pulse there is no GrowthBody yet. Keep the
                // animal's rig IDs too, so Restore can cut the missing branch.
                if(c.Person && id is >=1 and <=13)c.missing|=1<<id;
                else if(!c.cuts.Contains(id))c.cuts.Add(id);
                if(c.anatomy==null || !c.anatomy.nodes.TryGetValue(id,out var node) || !node.present)continue;
                var program=Autonomy(c.anatomy,id);
                if(!distant && program!=null && world!=null && actor.Surfaces.TryGetValue(id,out var surface) && surface)
                {
                    var branch=t.Survivors(c.anatomy,id);
                    if(branch.blocks.Count!=0)
                    {
                        autonomous??=new();
                        foreach(int part in branch.nodes.Keys)autonomous.Add(part);
                        var at=surface.transform.TransformPoint(node.bounds.center);
                        var cut=hit.point==default?actor.Joint(id).position:hit.point;
                        float extra=shooter?.Shots?.SeverBlood(actor,t.Stump(id),cut,vs,hit.WoundAxis)??0;
                        QueueFragment(c,branch,program,at,extra,cut-at);
                    }
                }
                c.anatomy.Sever(id,measured:true);
            }
            if(!distant)shooter?.Shots?.ThrowTissue(t,hit,vs,autonomous,c.body?.FallVelocity??default);
            c.Mark("Разрыв ткани");
        }
        // A load-bearing link can fail without an amputation or a change
        // in the number of native feet. Re-evaluate once per resolved hit.
        if(c.anatomy!=null && t.Alive)
        {
            if(c.motor?.Matches(c.anatomy)!=true || !c.motor.Fits(t))
                c.motor=GrowthMotor.Reassess(c.anatomy,c.motor,tissue:t);
            else c.motor.AssessLoad(c.anatomy,t);
            actor.growthMotor=c.motor;
            c.RefreshEffects(vs);
        }
        c.storedPace=c.LegPace;
        if(c.motor!=null?c.motor.Crawling || c.motor.supports==0:!t.CanWalk)
        {
            c.jumpAxis=default;c.charge=0;c.drive=default;
            if(t.Alive && c.Person && c.body!=null && c.motor==null)c.body.height=Mathf.Min(c.body.height,4.5f*vs);
        }
        if(!t.Flying && !c.Person)c.diving=false;
        if(!c.CanStrike || lostGrip)
        {
            c.body?.BreakStrike();
            CancelAim(c);
        }
        // The fall solver reads the surviving tissue and part bounds directly.
        // Leave the final cut on the same budget as a non-lethal wound.
        if(!distant)woundMeshes.Schedule(t,show:!t.Alive);
        if(!t.Alive)return;
        if(lostGrip)
        {
            // Re-mount on the next pickup. Dropping an item needs no new body.
            c.gripHand=c.motor!=null && t.CanHold(c.motor.hand)?c.motor.hand:t.Hand;
            c.refreshGrip=true;
            ReleaseGrip(c);
            if(c.motor!=null)c.RefreshEffects(vs);
            c.mount?.SetVisible(false);
        }
    }
}
