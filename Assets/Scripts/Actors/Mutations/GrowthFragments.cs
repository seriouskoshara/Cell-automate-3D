using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

internal sealed partial class VillagePopulation
{
    // Fragments have physics and hit surfaces but no inventory, lineage rights
    // or entry in the settlement's ordinary mutation/mitosis queue.
    internal sealed class Fragment
    {
        internal const float Mass=.35f;
        internal GrowthBody tissue;
        internal PlayerController body;
        internal BlockModel model;
        internal V position;
        internal Creature parent;
        internal string program;
        internal float time,delay,food;
        internal float cutVolume;
        internal V cutOffset;
        internal ActorLife life;
        internal bool mobile;
        internal void Hide()
        {
            if(body==null)return;
            position=body.pos;body.Dispose();body=null;
            ResidentModel.Release(model);model=null;
        }
    }
    internal readonly List<Fragment> fragments=new();

    static string Autonomy(GrowthBody b,int root)
    {
        if(b==null)return null;
        foreach(var n in b.nodes.Values)
            if(n.present && n.mature && b.Linked(n.id,root) &&
                n.program is "Self" or "Reflex" or "Star" or "Blob" or "Fragment" or "Bud" or "Embryo")return n.program;
        return null;
    }

    void LeaveBranch(Creature c,int root,bool passive)
    {
        if(c.anatomy==null || !c.anatomy.nodes.TryGetValue(root,out var n) || !n.present)return;
        var program=Autonomy(c.anatomy,root);
        if(program==null && !passive)return;
        var at=c.position+V.up*vs;
        if(c.body?.Actor && c.body.Actor.Surfaces.TryGetValue(root,out var surface) && surface)
            at=surface.transform.TransformPoint(n.bounds.center);
        QueueFragment(c,GrowthRun.Branch(c.anatomy,root),program,at);
    }

    void QueueFragment(Creature c,GrowthBody tissue,string program,V at,float cutVolume=0,V cutOffset=default)
    {
        if(tissue==null || tissue.blocks.Count==0 || world==null)return;
        bool mobile=program!=null && program!="Drop";
        var f=new Fragment{parent=c,tissue=tissue,program=program,mobile=mobile,position=at,
            cutVolume=cutVolume,cutOffset=cutOffset,
            time=mobile?program=="Reflex"?14:45:7,food=mobile?6:0};
        var a=tissue.blocks[0].Box;
        foreach(var b in tissue.blocks)a.Encapsulate(b.Box);
        V offset=new V(a.center.x,a.min.y,a.center.z);
        foreach(var n in tissue.nodes.Values)n.pivot-=offset;
        for(int i=0;i<tissue.blocks.Count;i++)
        {
            var b=tissue.blocks[i];b.min-=offset;tissue.blocks[i]=b;
        }
        tissue.Measure();
        fragments.Add(f);
        c.Mark((mobile?"Автономная часть • ":"Фрагмент • ")+tissue.nodes[tissue.blocks[0].partId].title);
    }

    void ShowFragment(Fragment f)
    {
        var source=Basis(f.parent);
        try{f.model=f.tissue.Materialize(source);}
        finally{ResidentModel.Release(source);}
        f.model.attachments.Clear();f.model.rig.enabled=false;
        f.model.parts.RemoveAll(p=>!f.tissue.nodes.ContainsKey(p.id));
        var bounds=BlockModelActor.ModelBounds(f.model);
        float unit=f.tissue.scale*vs;
        var controller=f.body=new PlayerController(world,registry,f.model,unit,1,fitPlayer:false,
            persistentLife:f.life,vitals:new VitalSettings{maxHP=Mathf.Clamp(f.tissue.blocks.Count*.012f,3,28)});
        f.life=controller.life;
        f.life.bodyMass=Fragment.Mass;
        controller.height=Mathf.Max(vs*.36f,bounds.size.y*unit);
        controller.radius=Mathf.Max(vs*.23f,Mathf.Max(bounds.extents.x,bounds.extents.z)*unit);
        controller.pos=f.position;
        controller.walkSpeed=f.mobile?f.program=="Blob"?.72f:1.35f:0;
        controller.Actor.grown=new GrowthContact(controller.Actor,f.tissue);
        controller.Actor.name=f.mobile?"Автономная ткань":"Отделённая ткань";
        controller.Step(0,0,vs,0,0,false);
        if(f.cutVolume>0)
        {
            shooter?.Shots?.StartWound(controller.Actor,0,controller.pos+f.cutOffset,vs,f.cutVolume,limb:true);
            f.cutVolume=0; // Повторная загрузка фрагмента не повторяет кровотечение.
        }
    }

    void MoveFragments(float dt)
    {
        for(int i=fragments.Count-1;i>=0;i--)
        {
            var f=fragments[i];f.time-=dt;f.delay-=dt;
            if(f.time<=0 || f.body?.life.Dead==true)
            {
                if(f.mobile)f.parent.Mark("Гибель автономной части");
                f.Hide();fragments.RemoveAt(i);continue;
            }
            if(!Loaded(f.position)){f.Hide();continue;}
            if(f.body==null)ShowFragment(f);
            var b=f.body;
            var delta=hero.pos-b.pos;
            var dir=f.mobile && !hero.life.Dead?Flat(delta).normalized:V.zero;
            if(f.mobile && f.food>0 && f.program is "Self" or "Star")
            {
                float heal=Mathf.Min(f.food,dt);
                b.life.Heal(heal);f.food-=heal;
            }
            b.Step(dt,0,vs,dir.x,dir.z,false);
            f.position=b.pos;
            if(!f.mobile || hero.life.Dead || f.delay>0 || hero.Bounds.SqrDistance(b.Bounds.center)>
                (b.radius+vs)*(b.radius+vs) || !Clear(b.Bounds.center,hero.Bounds.center))continue;
            f.delay=1.2f;
            float before=hero.life.HP;
            hero.life.Hit(new ActorHit(f.program=="Blob"?2:4,DamageType.Physical,"Отросток",hero.Bounds.ClosestPoint(b.Bounds.center)));
            float food=Mathf.Max(0,before-hero.life.HP);
            b.life.Heal(food*.5f);f.food+=food;f.time=Mathf.Min(45,f.time+food);
        }
    }
}
