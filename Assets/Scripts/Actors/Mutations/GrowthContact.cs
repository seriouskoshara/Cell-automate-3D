using System.Collections.Generic;
using UnityEngine;

// MeshFilter transforms include the joint pivot correction. Testing each candidate
// in that frame keeps both the shot and the reticle aligned with the drawn cells.
internal sealed partial class GrowthContact
{
    // The live model holds the published block order even after a cut.
    // Only a legacy contact or growth comparison needs a compact part index.
    readonly List<BlockModel.Block> blocks;
    int[] offsets,indices;
    readonly BlockModelActor actor;
    readonly GrowthBody body;
    internal void PoseChanged()=>frame=-1;
    int frame=-1;
    Bounds outside;
    internal Bounds Outside
    {
        get
        {
            if(frame==Time.frameCount)return outside;
            frame=Time.frameCount;
            outside=new Bounds(actor.transform.position,Vector3.zero);
            foreach(var f in actor.Surfaces.Values)
                if(f && f.sharedMesh && f.gameObject.activeSelf)
                    outside.Encapsulate(TissueBody.Enclose(f.transform.localToWorldMatrix,f.sharedMesh.bounds));
            outside.Expand(.02f);
            return outside;
        }
    }
    internal GrowthContact(BlockModelActor actor,GrowthBody body)
    {
        this.actor=actor;this.body=body;
        blocks=actor.model && actor.model.blocks.Count==body.blocks.Count?
            actor.model.blocks:new List<BlockModel.Block>(body.blocks);
    }

    bool PartRange(int id,out System.ArraySegment<int> range)
    {
        if(indices==null)
        {
            int high=0;
            foreach(var b in blocks)high=System.Math.Max(high,b.partId);
            offsets=new int[high+2];
            indices=new int[blocks.Count];
            foreach(var b in blocks)offsets[b.partId]++;
            for(int i=1;i<offsets.Length;i++)offsets[i]+=offsets[i-1];
            // Reverse scatter preserves block order within each part.
            for(int i=blocks.Count-1;i>=0;i--)indices[--offsets[blocks[i].partId]]=i;
        }
        range=default;
        if((uint)id>=offsets.Length-1 || offsets[id]==offsets[id+1])return false;
        range=new System.ArraySegment<int>(indices,offsets[id],offsets[id+1]-offsets[id]);
        return true;
    }

    internal bool Unchanged(int part,List<BlockModel.Block> next)
    {
        if(next==null || !PartRange(part,out var previous) || next.Count!=previous.Count)return false;
        for(int i=0;i<next.Count;i++)
        {
            var a=blocks[previous[i]];var b=next[i];
            if(!a.min.Equals(b.min) || a.divisions!=b.divisions || a.materialId!=b.materialId ||
                a.slope!=b.slope || a.houseFinish!=b.houseFinish || a.clothPin!=b.clothPin)return false;
        }
        return true;
    }

    internal int Part(Vector3 at)
    {
        if(actor && actor.tissue!=null)return actor.tissue.Part(at);
        if(!actor || !Outside.Contains(at))return 0;
        foreach(var pair in actor.Surfaces)
        {
            var surface=pair.Value;
            if(!surface || !surface.sharedMesh || !surface.gameObject.activeSelf || !PartRange(pair.Key,out var list))continue;
            var p=surface.transform.InverseTransformPoint(at);
            if(!surface.sharedMesh.bounds.Contains(p))continue;
            foreach(int i in list)if(blocks[i].Box.Contains(p))return pair.Key;
        }
        return 0;
    }

    internal float Protection(ActorHit hit)
    {
        if(hit.type!=DamageType.Physical || hit.point==default)return 1;
        int part=Part(hit.point);
        if(part==0 || !body.nodes.TryGetValue(part,out var n) || n.kind is not (GrowthKind.Armor or GrowthKind.Plate))return 1;
        // A shot through a physical shell pays per cell in TissueShot.Carve.
        // Applying its HP coefficient too would protect the exposed tissue
        // behind even a single remnant of a shattered plate.
        if(actor.tissue!=null && hit.FromShot && n.program is "HeartShield" or "LungShutters" or "BrainCrown")return 1;
        return 1-Mathf.Clamp(n.armor*(1-n.injury),0,.88f);
    }

    internal bool Raycast(Ray ray,ref float best,out MeshFilter struck)
    {
        if(actor && actor.tissue!=null)return actor.tissue.Raycast(ray,ref best,out struck);
        struck=null;
        if(!Outside.IntersectRay(ray,out float entry) || entry>=best)return false;
        foreach(var pair in actor.Surfaces)
        {
            var s=pair.Value;
            if(!s || !s.sharedMesh || !s.gameObject.activeSelf || !PartRange(pair.Key,out var list))continue;
            var inv=s.transform.worldToLocalMatrix;
            var dir=inv.MultiplyVector(ray.direction);
            float scale=dir.magnitude;
            var local=new Ray(inv.MultiplyPoint3x4(ray.origin),dir);
            if(!s.sharedMesh.bounds.IntersectRay(local,out float d) || d>=best*scale)continue;
            foreach(int i in list)
            {
                var b=blocks[i];
                if(b.Box.Contains(local.origin))d=0;
                else if(!b.Box.IntersectRay(local,out d) || d<0 || d>=best*scale)continue;
                best=d/scale;struck=s;
            }
        }
        return struck;
    }
}

internal sealed partial class VillagePopulation
{
    void BindGrowth(Creature c,PlayerController body)
    {
        if(c.anatomy==null || !body.Actor)return;
        c.RefreshEffects(vs);
        var contact=body.Actor.grown=new GrowthContact(body.Actor,c.anatomy);
        c.life.localProtection=hit=>contact.Protection(hit)*(1-(c.effects?.Resistance(hit.type)??0));
        body.Actor.growthBody=c.anatomy;body.Actor.growthMotor=c.motor;
        c.fittedHeight=c.fitDelay=0;
        if(body==c.body)FitStance(c,body);
    }

    void FitStance(Creature c,PlayerController body)
    {
        var motor=c.motor;
        if(motor==null || c.burialSize.x!=0)return;
        float height=Mathf.Max(vs,motor.Height*body.Actor.ModelUnit);
        float width=Mathf.Lerp(c.diameter*.5f,c.diameter*.8f,Vector3.Cross(motor.normal,Vector3.up).magnitude)*vs;
        if(body==c.body && (width>body.radius || height>body.height) &&
            PlayerController.Blocked(world,registry,body.pos,vs,width,height,out _,body))
        {c.fitDelay=.4f;return;}
        if(body==c.body){c.fittedHeight=motor.Height;c.fittedNormal=motor.normal;c.fitDelay=0;}
        body.height=height;body.radius=width;
        neighbors.widest=Mathf.Max(neighbors.widest,width);
    }

    void Practice(Creature c,float dt)
    {
        if(c.motor==null || !c.body.Actor)return;
        if((c.fittedHeight!=c.motor.Height || c.fittedNormal!=c.motor.normal) && (c.fitDelay-=dt)<=0)
            FitStance(c,c.body);
        c.motor.traction=c.body.Grounded?Mathf.Clamp(c.life.surface.Walk*(c.effects?.traction??1),0,1.6f):0;
        c.motor.Step(c.anatomy,dt,c.body.Actor.BalanceMotion);
    }

    internal void RefreshMotor(Creature c)
    {
        bool could=c.CanGrip;int held=c.motor?.hand??0;
        c.motor=GrowthMotor.Reassess(c.anatomy,c.motor,c.life.tissue);
        if(c.body?.Actor)c.body.Actor.growthMotor=c.motor;
        c.RefreshEffects(vs);
        if(c.body==null){c.storedPace=c.motor.CruiseFactor;return;}
        if(!c.CanGrip && could)ReleaseGrip(c);
        if(c.CanGrip!=could || held!=c.motor.hand)
        {
            if(c.life.tissue is TissueBody grid)c.gripHand=grid.CanHold(c.motor.hand)?c.motor.hand:grid.Hand;
            ChangeEquipment(c);
        }
    }

    void WoundGrowth(Creature c,int part,float loss)
    {
        if(part<=0)return;
        if(c.anatomy==null)
        {
            // Damage between spawn and the first pulse must survive the first snapshot.
            if(!growthEnabled || config?.tissueGrowth!=true)return;
            float prior=c.condition.TryGetValue(part,out var priorDamage)?priorDamage.injury:0;
            c.condition[part]=(1,Mathf.Clamp01(prior+loss/64f));
            return;
        }
        if(!c.anatomy.nodes.TryGetValue(part,out var node))return;
        if(node.injury==0)c.Mark("Ранение · "+node.title);
        node.injury=Mathf.Clamp01(node.injury+loss*(1-Mathf.Clamp(c.effects?.clot??0,-.5f,.7f))/Mathf.Max(22,Mathf.Pow(node.volume,1f/3)*3));
        bool severing=part>=32 && node.injury>=1;
        if(!severing)
        {
            c.motor=GrowthMotor.Reassess(c.anatomy,c.motor,tissue:c.life.tissue);
            if(c.body?.Actor)c.body.Actor.growthMotor=c.motor;
            c.RefreshEffects(vs);
        }
        if(node.kind==GrowthKind.Sac)
        {
            int leak=Mathf.Min(Mathf.FloorToInt(node.fill),Mathf.FloorToInt(loss*.1f),12);
            if(shooter!=null && GrowthEffects.IsEmitter(node.program) && node.program!="Blast")
                ConnectGland(c,node.program);
            if(GrowthEffects.IsEmitter(node.program) && node.program!="Blast" && shooter!=null && c.substance>0 &&
                node.program is not ("Electric" or "Ray") && c.body.Actor.Surfaces.TryGetValue(part,out var surface) && surface)
            {
                var cell=surface.transform.TransformPoint(node.bounds.center)/vs;
                for(int i=0;i<leak;i++)
                {
                    if(!shooter.Emit(cell,c.substance,Quaternion.Euler(0,i*137,0)*Vector3.forward*3))break;
                    node.fill--;c.reserve=Mathf.Max(0,c.reserve-1);
                }
            }
        }
        if(severing)
        {
            c.Mark("Отделение · "+node.title);
            LeaveBranch(c,part,true);
            c.anatomy.Sever(part);c.cuts.Add(part);
            c.motor=GrowthMotor.Reassess(c.anatomy,c.motor);
            c.RefreshEffects(vs);
            if(!c.CanGrip)ReleaseGrip(c);
            ChangeModel(c);
        }
    }
    // Every caller hides the mount, updates it, rebuilds the body or
    // retires the actor. Never build an intermediate unarmed model.
    void ReleaseGrip(Creature c)
    {
        c.body?.BreakStrike();
        if(c.rifle!=null)
        {
            c.rifle.position=c.position;c.rifle.holder=0;c.rifle.reload=0;c.rifle=null;
            Stats(c);
        }
        if(c.tool!=null)DropTool(c,rebuild:false);
    }
}
