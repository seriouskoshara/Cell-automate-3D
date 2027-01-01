#if UNITY_EDITOR
using System;
using UnityEngine;

public static class ToolGraftTests
{
    public static void Run(System.Text.StringBuilder report=null)
    {
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try{VillagePopulation.CheckToolGraft(new GrowthBody(source));}
        finally{ResidentModel.Release(source);}
        report?.AppendLine("PASS Живая рукоять · шесть инструментов, потеря кисти, митоз, повтор и восстановление");
    }
}

internal sealed partial class VillagePopulation
{
    internal static void CheckToolGraft(GrowthBody basis)
    {
        void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException("Живая рукоять · "+detail);
        }
        var change=GrowthEvent.Signal("ToolGraft",777,1,1,100,12,GrowthError.None);
        Check(!GrowthRun.HasTarget(basis,change.Rule,14),"рост на туловище");
        var grown=GrowthRun.Apply(basis,change);
        Check(grown.Usable(basis.next) && grown.nodes[basis.next].parent==12 &&
            grown.blocks.Exists(b=>b.partId==basis.next && b.materialId==GrowthBody.Tendon),"ткань левой манжеты");
        Check(GrowthSeries.Digest(grown)==GrowthSeries.Digest(GrowthRun.Apply(basis,change.Copy())),"повтор роста");
        var saved=GrowthSnapshot.Unpack(GrowthSnapshot.Pack(grown));
        var resident=new Resident{settings=new VillageCatalog()};
        var split=new GrowthJob{leftTool=GraftedOnLeft(grown)};
        var fork=new Implement(1,ToolKind.Fork,Vector3.zero){holder=1};
        var parent=new Creature{id=1,tool=fork};
        var left=new Creature{id=2,side=-1,kind=Species.Human,root=1,resident=resident};
        var right=new Creature{id=3,side=1};
        InheritTool(parent,left,split);
        InheritTool(parent,right,split);
        Size(left);
        var inherited=grown.Copy();
        Inherit(inherited,-1);
        left.Attach(inherited,.25f);
        Check(parent.tool==null && right.tool==null && left.tool==fork && fork.holder==2 && fork.graftHand==12,
            "один предмет на исходной левой половине");
        var both=GrowthRun.Apply(grown,GrowthEvent.Signal("ToolGraft",777,2,2,90,13,GrowthError.None));
        left.Attach(both,.25f);
        left.motor=GrowthMotor.Reassess(both,left.motor);
        left.RefreshEffects(.25f);
        Check(both.Usable(grown.next) && left.tool==fork && left.motor.hand==12 && GraftedOnLeft(both,12),
            "вторая манжета не перехватывает вилы");
        foreach(var weapon in resident.settings.weapons)
        {
            if(weapon.id<=ToolKind.Rifle)continue;
            var item=new Implement(1,weapon.id,Vector3.zero){holder=1};
            var c=new Creature{id=1,root=1,kind=Species.Human,resident=resident,tool=item,position=Vector3.one};
            Size(c);
            c.Attach(basis,.25f);
            Check(!c.ToolGrafted && c.motor.hand==13,"обычный хват");
            c.history.Add(change);
            c.Attach(grown,.25f);
            Check(c.ToolGrafted && c.effects.attacker==12 && item.graftHand==12 && c.GraftTitle!="","кисть · "+weapon.id);
            int marks=c.changes.Count;
            c.UnloadGrowth();
            var restored=saved.Copy();
            c.Attach(restored,.25f);
            Check(c.tool==item && item.holder==1 && c.ToolGrafted && c.changes.Count==marks,"повтор при загрузке");
            var push=ContactImpulse(c,Vector3.forward);
            Check(weapon.id switch
            {
                ToolKind.Knife=>Windup(c)<weapon.windup,
                ToolKind.Fork=>push.z<0,
                ToolKind.Axe=>push.z>weapon.push*c.mass,
                ToolKind.Rake=>push.z<weapon.push*c.mass,
                ToolKind.Shovel=>push.y>0 && push.z>0,
                ToolKind.Scythe=>push.x>0 && Mathf.Approximately(push.z,0),
                _=>false
            },"эффект · "+weapon.id);
            restored.Sever(weapon.id==ToolKind.Knife?basis.next:12);
            c.Attach(restored,.25f);
            c.RefreshEffects(.25f);
            Check(c.CanGrip && c.tool==null && item.holder==0 && item.graftHand==0 &&
                item.position==c.position && c.changes.Count==marks+1,"один сброс при уцелевшей второй кисти");
        }
    }
}
#endif
