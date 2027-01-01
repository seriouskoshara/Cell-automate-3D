#if UNITY_EDITOR
using System;
using System.Text;
using UnityEngine;

public static class GlandTests
{
    public static void Run(StringBuilder report=null)
    {
        var basis=GrowthSeries.Actors(777)[1];
        var fan=Grow(basis,"SpitFan",2);
        var pitch=Grow(basis,"PitchMaw",1);
        var hood=Grow(basis,"SmokeHood",1);
        report?.AppendLine("PASS Независимые железы и повтор роста");
        if(!Application.isPlaying)return;
        var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        using var catalog=new HouseCatalog(lib,null);
        var plan=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog{controlStreet=true});
        using var pop=new VillagePopulation(plan,.25f);
        pop.CheckGlands(lib,fan,pitch,hood);
        report?.AppendLine("PASS Плевки, отсечение железы, препятствие и дым при ранении");
    }

    static GrowthBody Grow(GrowthBody basis,string id,int count)
    {
        var e=GrowthEvent.Signal(id,777,1,1,0,forced:GrowthError.None);
        var result=GrowthRun.Apply(basis,e);
        GrowthSeries.Validate(result);
        var fx=GrowthEffects.Read(result,GrowthMotor.Assess(result),.25f,false);
        if(fx.glands.Count!=count || result.tick<=0 ||
            GrowthSeries.Digest(GrowthRun.Apply(basis,e.Copy()))!=GrowthSeries.Digest(result))
            throw new InvalidOperationException("Рост железы · "+id);
        return result;
    }
}

public partial class FreeParticles
{
    internal int GlandDrops(byte material)
    {
        int n=0;
        for(int i=0;i<count;i++)if(pmat[i]==material)n++;
        return n;
    }
}

internal sealed partial class VillagePopulation
{
    internal void CheckGlands(MaterialLibrary lib,GrowthBody fan,GrowthBody pitch,GrowthBody hood)
    {
        void Check(bool ok,string reason)
        {
            if(!ok)throw new InvalidOperationException("Железы · "+reason);
        }
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        var fixture=new TestFixture(reg,777,1,3,6,30);
        var e=fixture.Make(96,48,96);
        var fp=new FreeParticles(e.w,e.ops,reg,64);
        fp.SetLibrary(lib);
        var player=PlayerController.Stationary(e.w,reg,new Vector3(48,5,62)*vs);
        var enemy=PlayerController.Stationary(e.w,reg,new Vector3(48,5,24)*vs);
        var gun=new Shooter(e.w,reg,fp,player,null,e.ops,lib);
        try
        {
            Configure(new EvolutionSettings{rate=3,refill=0});
            Connect(e.w,reg,e.ops,player,null,lib,gun);
            var c=new Creature{id=1,root=1,kind=Species.Human,position=enemy.pos,
                body=enemy,target=player,visible=true};
            Size(c);
            Observe(c);
            c.Attach(fan,vs);
            int left=c.effects.glands[0],right=c.effects.glands[1];
            int wall=e.w.Idx(48,11,45);
            e.ops.Create(wall,1);
            Emit(c,1,false);
            Check(fp.count==0 && fan.nodes[left].fill==6,"стена");
            e.ops.Clear(wall);
            c.visible=false;
            Emit(c,.01f,false);
            Check(fp.count==0,"скрытая цель");
            c.visible=true;
            Emit(c,.01f,false);
            Emit(c,.01f,false);
            Check(fp.GlandDrops(GlandMaterial("Acid"))==6 && fan.nodes[right].fill==3,"двойной веер и интервал");
            fan.Sever(left);
            c.Attach(fan,vs);
            Emit(c,1,false);
            Check(fp.count==9 && fan.nodes[right].fill==0 && fan.nodes[left].fill==3,"отстрел одного зоба");
            Emit(c,1,false);
            Check(fp.count==9,"исчерпанный резерв");
            c.outlets.Clear();
            c.Attach(pitch,vs);
            Emit(c,1,false);
            Check(fp.GlandDrops(GlandMaterial("Fire"))==1 && fp.GlandDrops(GlandMaterial("Oil"))==2 &&
                c.reserve==6,"смола и летящая искра");
            c.outlets.Clear();
            c.Attach(hood,vs);
            Emit(c,3,false);
            byte smoke=GlandMaterial("Smoke");
            Check(fixture.CountId(e,smoke)==0,"дым до ранения");
            c.life.Hit(new ActorHit(1,DamageType.Physical,"Проверка воротника"));
            Emit(c,.01f,false);
            Check(fixture.CountId(e,smoke)==8 && c.reserve==0 && !c.hurt,"защитное облако");
        }
        finally{gun.Dispose();player.Dispose();enemy.Dispose();fp.Dispose();}
    }
}
#endif
