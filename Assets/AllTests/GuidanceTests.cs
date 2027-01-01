using System;
using UnityEngine;
using K=GunGraph.Kind;

internal static class GuidanceTests
{
    const float Step=1f/120;

    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Самонаведение тела · "+message);
    }

    internal static void Run(MaterialLibrary lib,MaterialRegistry reg)
    {
        Impacts(lib,reg);
        ContactShape(lib,reg);
        var gun=new NodeWeapon(lib,reg);
        var graph=GunGraph.Basic(K.Ball,false);
        var shape=graph.Add(K.Ball,0,0);shape.value=4;
        var compress=graph.Add(K.Compress,0,0);
        compress.links[0]=2;compress.links[4]=shape.id;compress.value=6;
        var guide=graph.Add(K.GuideBody,0,0);
        guide.links[0]=compress.id;guide.links[1]=compress.Wire(3);guide.value=8;
        var blast=graph.Add(K.Blast,0,0);
        blast.links[0]=guide.id;blast.links[2]=guide.Wire(1);blast.value=8;blast.interval=400;
        var error=BarrelProgram.Compile(graph,gun.materials,out var program);
        Check(error==null,error);
        gun.Install(0,graph,program);

        void Throw(bool near)
        {
            using var range=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Dummy,0);
            range.UseNodes(gun);
            range.aim=new Vector3(near?56.5f:29.5f,3.5f,16.5f);
            Check(range.Shoot(),"спуск");
            for(int i=0;i<120 && !range.world.rangeBodies;i++)range.Tick(Step);
            var manager=range.world.rangeBodies;
            var shots=range.shots;
            Check(manager && manager.BodyCount==1 && shots.GuidedCount==1 && shots.GraphContacts==1,
                "сжатие и запуск одного тела");
            Rigidbody body=null;
            foreach(int cell in manager.GraphCells){body=BodyManager.GraphBody(range.world,cell);break;}
            Check(body && !body.useGravity,"отключение гравитации на время подъёма");
            var start=body.worldCenterOfMass;
            var target=range.particles.combat.Enemy;
            for(int i=0;i<240;i++)
            {
                // После захвата цель уходит вбок дальше радиуса шара.
                if(near && i>165 && i<182)target.pos+=Vector3.forward*.14f;
                range.Tick(Step);
                if(i==90 || i==150)
                    Check(shots.GuidedCount==1 && shots.GraphBlasts==0 && range.Hits==0 &&
                        Vector3.Distance(body.worldCenterOfMass,start+Vector3.up*(8*WeaponRange.Unit))<.1f,
                        "зависание на высоте восьми клеток, шаг "+i);
            }
            Check(shots.GuidedCount==0,"завершение наведения");
            if(near)
                Check(shots.GraphBlasts==0 && range.Hits==1 && range.Life.HitVersion==1 &&
                    range.Life.HP<range.Life.Max && range.Life.Last.source=="Удар предмета" && body.useGravity,
                    "один физический удар по движущейся цели без взрыва");
            else
                Check(shots.GraphBlasts==1 && range.Hits==0 && range.Life.HP==range.Life.Max,
                    "один взрыв при отсутствии цели в радиусе поиска");
        }
        Throw(true);
        Throw(false);
        graph.Remove(guide);
        Check(blast.links[0]==0 && blast.links[2]==0,"снятие наведения отсоединяет ветвь «Нет цели»");

        // Свободное падение без выстрела проверяет контакт с самой тканью.
        using var resident=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Resident,0);
        var ops=new CellOperations(resident.world){previewOnly=true};
        ops.SetKinds(reg.kind);
        var bodies=BodyManager.ForCompression(resident.world,ops,reg);
        var stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        var round=new GunRound{radius=2,volume=33};
        Check(bodies && bodies.Compress(new Vector3Int(22,29,16),round,stone,resident.particles),
            "создание камня над жителем");
        var life=resident.Life;
        for(int i=0;i<120 && life.HitVersion==0;i++)resident.Tick(Step);
        Check(life.HitVersion==1 && life.Last.source=="Удар предмета" && resident.Tissue.Removed>0 &&
            resident.Tissue.LastPart==(int)ResidentLimbs.Joint.Head && life.Last.point.y/WeaponRange.Unit>16,
            $"падающий камень, ударов {life.HitVersion}, точка {life.Last.point}, часть {resident.Tissue.LastPart}, снято {resident.Tissue.Removed}");
    }

    // Один брусок, одинаковая энергия. При ударе торцом след уже и глубже.
    static void ContactShape(MaterialLibrary lib,MaterialRegistry reg)
    {
        var host=new GameObject("Impact test");
        host.SetActive(false);
        try
        {
            var box=host.AddComponent<BoxCollider>();
            box.size=new Vector3(.84f,.12f,.32f);
            var boxes=new System.Collections.Generic.List<(int,int,BoxCollider)>{(0,0,box)};
            (float width,float depth) Scar(Quaternion rotation)
            {
                using var r=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Resident,0);
                var axis=Vector3.down;
                var start=new Vector3(22.5f,26,16.75f)*WeaponRange.Unit;
                var trace=new ActorSweep(start,axis*3,box.size,rotation,false);
                var h=new ActorSweep.Hit{time=float.PositiveInfinity};
                r.Tissue.Sweep(trace,ref h);
                Check(h.time<=1,"касание бруска");
                var shape=new BodyManager.Strike(boxes,rotation,start+axis*(3*h.time),axis,WeaponRange.Unit);
                var hit=new ActorHit(20,DamageType.Physical,"Удар предмета",h.point);
                var head=r.Victim.Actor.Surfaces[(int)ResidentLimbs.Joint.Head].transform.localToWorldMatrix;
                Check(r.Tissue.Damage(hit,hit.amount,strike:shape),"проход бруска");
                var mark=new Bounds();
                bool any=false;
                foreach(var cell in r.Tissue.scars.Cells)
                    if(cell.part==(int)ResidentLimbs.Joint.Head)
                    {
                        var p=head.MultiplyPoint3x4(((Vector3)cell.at+Vector3.one*.5f)/16);
                        if(!any)mark.center=p;
                        mark.Encapsulate(p);
                        any=true;
                    }
                Check(any && r.Tissue.Removed>0,"след бруска на голове");
                return (mark.size.x,mark.size.y);
            }
            var flat=Scar(Quaternion.identity);
            var tip=Scar(Quaternion.Euler(0,0,90));
            Check(flat.width>tip.width && flat.depth<tip.depth,$"форма раны, плашмя {flat}, торцом {tip}");
        }
        finally{UnityEngine.Object.Destroy(host);}
    }

    static void Impacts(MaterialLibrary lib,MaterialRegistry reg)
    {
        ActorHit Strike(float mass,float speed)=>ActorContact.DebrisHit(false,mass,Vector3.right*speed,default);
        var light=Strike(156,22);
        var heavy=Strike(3453,22);
        Check(heavy.amount>light.amount && heavy.amount>25 && heavy.impulse.x>light.impulse.x &&
            heavy.amount>Strike(3453,12).amount && Strike(3453,3).amount==0,"масса, скорость и передача импульса");
        using var r=new WeaponRange(lib,reg,new Shotgun(lib,reg),WeaponRange.Target.Dummy,0);
        var ops=new CellOperations(r.world){previewOnly=true};
        ops.SetKinds(reg.kind);
        byte stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        for(int y=4;y<21;y++)
        for(int z=11;z<=21;z++)ops.Create(r.world.Idx(71,y,z),stone);
        var bodies=BodyManager.ForCompression(r.world,ops,reg);
        var ball=bodies.Compress(new Vector3Int(59,10,16),new GunRound{radius=1,volume=7},stone,r.particles);
        ball.linearVelocity=Vector3.right*14;
        for(int i=0;i<35 && r.Life.HitVersion<2;i++)r.Tick(Step);
        Check(r.Life.HitVersion==2 && r.Life.Last.source=="Удар о препятствие" &&
            ball.linearVelocity.x>=0 && ball.linearVelocity.x<14,"предмет отбросил мишень в стену");
    }
}
