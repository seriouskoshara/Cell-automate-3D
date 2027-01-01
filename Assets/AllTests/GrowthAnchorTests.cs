#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEditor;

public static class GrowthAnchorTests
{
    public static void Run(System.Text.StringBuilder report=null)
    {
        var basis=GrowthSeries.Actors(777)[1];
        GrowthBody Grow(string program,int part,bool floor,bool wall)
        {
            var signal=GrowthEvent.Signal(program,777,1,1,0,part,GrowthError.None);
            var grown=GrowthRun.Apply(basis,signal);
            GrowthSeries.Validate(grown);
            var fx=GrowthEffects.Read(grown,GrowthMotor.Assess(grown),.25f,false);
            if((fx.groundNode!=0)!=floor || (fx.wallNode!=0)!=wall ||
                GrowthSeries.Digest(grown)!=GrowthSeries.Digest(GrowthRun.Apply(basis,signal.Copy())))
                throw new InvalidOperationException("Врастание · "+program+" · "+grown.status);
            return grown;
        }
        var foot=Grow("GroundSpur",9,true,false);
        var arm=Grow("WallHook",11,false,true);
        Grow("Root",9,true,false);
        Grow("Mycelium",14,true,true);
        Grow("Sucker",11,false,true);
        report?.AppendLine("PASS Пять органов врастания и повтор роста");
        if(!Application.isPlaying)return;
        UnityEngine.Object.FindAnyObjectByType<WorldController>()?.JoinSimulation();
        bool support=SupportEvents.Enabled;
        SupportEvents.Enabled=false;
        try
        {
            var lib=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
            using var catalog=new HouseCatalog(lib,null);
            var plan=new VillagePlan(catalog,lib,777,false,55,settings:new VillageCatalog{controlStreet=true});
            using var pop=new VillagePopulation(plan,.25f);
            pop.CheckAnchors(lib,foot,arm);
            report?.AppendLine("PASS Гряда, уклонение, разрушение, гарпун, потеря конечности и сдвиг окна");
        }
        finally{SupportEvents.Enabled=support;}
    }
}

internal sealed partial class VillagePopulation
{
    internal void CheckAnchors(MaterialLibrary lib,GrowthBody foot,GrowthBody arm)
    {
        void Check(bool ok,string detail)
        {
            if(!ok)throw new InvalidOperationException("Врастание · "+detail);
        }
        var reg=new MaterialRegistry();
        reg.Build(lib,30);
        var env=new TestFixture(reg,777,1,3,6,30).Make(96,48,96);
        var start=new Vector3(48.5f,5,24.5f)*vs;
        var player=PlayerController.Stationary(env.w,reg,start+Vector3.forward*4);
        var c=new Creature{id=1,root=1,kind=Species.Human,position=start,target=player,visible=true};
        Size(c);
        var body=c.body=new PlayerController(env.w,reg,persistentLife:c.life){pos=start,radius=.625f,height=3};
        try
        {
            Connect(env.w,reg,env.ops,player,null,lib,null);
            for(int x=44;x<=52;x++)for(int z=20;z<=44;z++)ops.Create(world.Idx(x,4,z),2);
            body.Step(.025f,0,vs,0,0,false);
            Check(body.Grounded && SurfaceAffinity(c)=="GroundSpur","сигнал земли");
            c.Attach(foot,vs);
            Check(AnchorAction(c,player,4,.02f) && c.life.braced && !c.anchor.wall,"врастание в землю");
            DrawAnchors();
            float hp=player.life.HP;
            AdvanceAnchor(c,.4f);
            Check(player.life.HP==hp,"подготовка удара");
            AdvanceAnchor(c,.54f);
            Check(player.life.HP<hp && player.life.impulse.y>0 && c.anchor.fired && !c.life.braced,"подброс");
            hp=player.life.HP;
            AdvanceAnchor(c,.05f);
            AdvanceAnchor(c,.3f);
            Check(player.life.HP==hp && !c.anchor.Active && rooted.Count==0 &&
                !AnchorAction(c,player,4,.02f),"один удар и восстановление");
            Check(TryAnchor(c,player,false),"повторный захват");
            player.pos+=Vector3.right*2;
            AdvanceAnchor(c,.95f);
            Check(player.life.HP==hp,"уклонение от отмеченной линии");
            c.Unroot();
            player.pos-=Vector3.right*2;
            Check(TryAnchor(c,player,false),"опора перед разрывом");
            ops.Clear(world.Idx(48,4,32));
            AdvanceAnchor(c,.95f);
            Check(player.life.HP==hp && !c.anchor.Active && rooted.Count==0,"разрыв пола");
            ops.Create(world.Idx(48,4,32),2);
            int wall=world.Idx(51,11,24);
            ops.Create(wall,8);
            Check(SurfaceAffinity(c)=="WallHook","сигнал стены");
            c.Attach(arm,vs);
            Check(TryAnchor(c,player,true),"стеновой захват");
            ops.Clear(wall);
            Check(!AdvanceAnchor(c,.8f) && player.life.HP==hp && !c.life.braced,"разрушение стены до выстрела");
            ops.Create(wall,8);
            Check(TryAnchor(c,player,true),"захват дерева");
            AdvanceAnchor(c,.8f);
            DrawAnchors();
            Check(player.life.HP<hp && player.life.impulse.z<0 && world.g[wall]==0,"гарпун и вырванная доска");
            c.Unroot();
            ops.Create(wall,1);
            Check(TryAnchor(c,player,true),"захват камня");
            arm.Sever(11);
            Check(!AdvanceAnchor(c,.8f) && world.g[wall]==1 && !c.life.braced,"утрата основания крюка");
            c.Attach(foot,vs);
            Check(TryAnchor(c,player,false),"опора у границы окна");
            world.SetWindow(1,0);
            Check(AdvanceAnchor(c,.1f),"опора остаётся в окне");
            world.SetWindow(4,0);
            Check(!AdvanceAnchor(c,.1f) && rooted.Count==0 && !c.life.braced,"опора за окном");
        }
        finally{c.Unroot();body.Dispose();player.Dispose();}
    }
}
#endif
