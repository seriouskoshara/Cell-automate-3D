using System;
using System.Text;
using UnityEngine;
using Cover=TissueBody.Cover;

public static class TissueReactionTests
{
    internal static void Check(bool ok,string detail)
    {
        if(!ok)throw new InvalidOperationException("Покровы • "+detail);
    }

    static Vector3Int Site(TissueBody t,int part,Cover kind,bool pair=false)
    {
        var g=t.parts[part];
        for(int k=0;k<g.pages.Length;k++)if(g.pages[k]!=null)
        for(int i=0;i<8;i++)
        {
            var p=g.Origin(k)+new Vector3Int(i&1,i>>2,(i>>1)&1)*4;
            if(t.Layer(g,p,out _)==kind && (!pair || t.Layer(g,p+Vector3Int.right*4,out _)==kind))return p;
        }
        throw new Exception($"Нет участка {kind} на части {part}");
    }

    public static void Run(MaterialLibrary lib,StringBuilder log)
    {
        var reg=new MaterialRegistry();reg.Build(lib,30);
        var c=reg.surfaces;
        var model=ResidentModel.Create(new ResidentLook{build=ResidentLook.Build.М2,hat=ResidentLook.Hat.Нет});
        try
        {
            var life=new ActorLife();
            var scars=new BodyScars();
            var t=TissueBody.Create(model,true,scars);
            life.BindTissue(t);
            var hair=Site(t,5,Cover.Hair,true);
            var cloth=Site(t,14,Cover.Cloth,true);
            var skin=Site(t,13,Cover.Tissue);
            var head=t.parts[5];var chest=t.parts[14];var hand=t.parts[13];
            int before=head.count,torso=chest.count;
            t.Deposit(head,hair,c.fire,.8f,c);
            t.React(life,c);
            Check(t.reaction.burning==1 && t.Removed==0,"локальное зажигание");
            t.React(life,c);
            Check(scars.coatings[(5,hair+Vector3Int.right*4)].heat>0,"тепло по соседству");
            t.React(life,c);
            Check(head.count<before && chest.count==torso && !t.Pending && life.HitVersion==1,"выгорание волос");
            Check(TissueBody.Create(model,true,new BodyScars()).parts[5].count==before,"шаблон не испорчен");
            t.smother=true;
            for(int i=0;i<15;i++)t.React(life,c);
            Check(t.reaction.burning==0,"погашено");
            t.smother=false;
            t.Deposit(chest,cloth,c.water,1,c);
            t.Deposit(chest,cloth,c.fire,.9f,c);
            t.React(life,c);
            Check(t.reaction.soaked>0 && t.reaction.burning==0 && life.surface.steam>0 &&
                scars.coatings[(14,cloth+Vector3Int.right*4)].wet>0,"намокание, капиллярный перенос, пар");
            life.surface.Tick(life,c,.1f,default);
            Check(life.surface.Walk<1 && life.surface.Jump<1,"тяжесть воды");
            for(int i=0;i<165;i++)t.React(life,c);
            life.surface.Tick(life,c,.1f,default);
            Check(t.reaction.soaked==0 && t.reaction.load==0 && life.surface.Walk==1,"высыхание");
            life.settings.fire=1;
            for(int i=0;i<6;i++){t.Deposit(hand,skin,c.fire,1,c);t.React(life,c);}
            Check(!scars.coatings.TryGetValue((13,skin),out var protectedHand) || protectedHand.burn==0,"иммунитет");
            life.settings.fire=0;
            for(int i=0;i<6;i++){t.Deposit(hand,skin,c.fire,1,c);t.React(life,c);}
            life.surface.Tick(life,c,.1f,default);
            Check(scars.coatings[(13,skin)].burn>.12f && t.reaction.pain>0 && life.surface.Reload<1 &&
                t.reaction.AimLoss>0 && chest.count==torso,"ожог кисти и разброс");
            var child=scars.Copy();
            var restored=TissueBody.Create(model,true,child);
            Check(restored.parts[5].count==head.count && restored.parts[13].dirty.Count>0,"восстановление");
            child.Repair(13);
            Check(scars.coatings.ContainsKey((13,skin)) && !child.coatings.ContainsKey((13,skin)),"ремонт копии");
            byte acid=(byte)lib.materials.FindIndex(m=>m.name=="Acid");
            int old=chest.count;
            for(int i=0;i<7;i++){t.Deposit(chest,cloth,acid,1,c);t.React(life,c);}
            Check(chest.count<old && life.Last.type==DamageType.Chemical,"послойная коррозия");
            var dry=TissueBody.Create(model,true,new BodyScars());
            life.BindTissue(dry);
            var shirt=dry.parts[14];
            byte oil=(byte)lib.materials.FindIndex(m=>m.name=="Oil");
            dry.Deposit(shirt,cloth,oil,1,c);
            dry.Deposit(shirt,cloth,c.fire,.25f,c);
            dry.React(life,c);
            Check(dry.reaction.burning==1 && dry.scars.coatings[(14,cloth)].fuel<1,"масло поддерживает слабое пламя");
            for(int i=0;i<8;i++)dry.React(life,c);
            Check(shirt.count<torso && dry.reaction.burning>0,"прогорание и распространение по рубашке");
            Check(TissueBody.CoverOf(13,false)==Cover.Hide && TissueBody.CoverOf(13,true)==Cover.Hair &&
                TissueBody.CoverOf(105,true)==Cover.Hair,"разные палитры");
            log.AppendLine("PASS Покровы • волосы, кожа, одежда, вода, кислота, сопротивление, копирование и ремонт");
            if(Application.isPlaying)Integration(lib,reg,model,cloth,hair,log);
        }
        finally{ResidentModel.Release(model);}
    }

    static void Integration(MaterialLibrary lib,MaterialRegistry reg,BlockModel model,Vector3Int cloth,Vector3Int hair,StringBuilder log)
    {
        const float vs=.25f;
        var e=new TestFixture(reg,777,1,3,6,30).Make(48,32,48);
        var b=new PlayerController(e.w,reg,model,vs*ResidentLook.WorldScale,5,fitPlayer:false)
            {pos=new Vector3(24,4,24)*vs,height=16*vs};
        try
        {
            for(int x=0;x<48;x++)for(int z=0;z<48;z++)e.ops.Create(e.w.Idx(x,3,z),1);
            b.Visual.position=b.pos;
            var t=b.Actor.tissue=TissueBody.Create(model,true,new BodyScars(),b.Actor);
            b.life.BindTissue(t);
            var contacts=new ActorContact(b,e.w,e.ops,reg,vs);
            Vector3 Center(int part,Vector3Int at)=>b.Actor.Surfaces[part].transform.TransformPoint(((Vector3)at+Vector3.one*2)/16);
            var xyz=Vector3Int.FloorToInt(Center(14,cloth)/vs);
            int k=e.w.Idx(xyz.x,xyz.y,xyz.z);
            e.ops.Create(k,reg.surfaces.water,1);
            var original=b.Actor.Surfaces[14].sharedMesh;
            contacts.CaptureReach();
            contacts.Prepare(.2f,null);
            contacts.Update(.2f,true);
            Check(t.reaction.soaked>0,$"контакт с водой {xyz} • {b.Bounds} • {t.reaction.load}");
            Check(b.Actor.Surfaces[14].sharedMesh!=original,"обновление мокрого меша");
            e.ops.Clear(k);
            t.Layer(t.parts[5],hair,out ulong mask);
            int i=0;
            Check(mask!=0,"открытые волосы");
            while((mask&(1UL<<i))==0)i++;
            var strand=hair+new Vector3Int(i&3,i>>4,(i>>2)&3);
            var point=b.Actor.Surfaces[5].transform.TransformPoint(((Vector3)strand+Vector3.one*.5f)/16);
            b.life.ApplyMaterial(reg.surfaces.fire,.9f,reg.surfaces,point);
            contacts.Update(.1f);
            Check(t.reaction.burning>0,"мокрая куртка не гасит голову");
            using var catalog=new HouseCatalog(lib,null);
            var plan=new VillagePlan(catalog,lib,777,true,55);
            using var pop=new VillagePopulation(plan,vs);
            pop.Connect(e.w,reg,e.ops,b,null,lib,null);
            pop.CheckMaterialResponse(b,contacts);
            var flame=Vector3Int.FloorToInt(point/vs);
            int hot=e.w.Idx(flame.x,flame.y,flame.z);
            e.ops.Create(hot,reg.surfaces.fire);
            contacts.Update(.2f);
            Check(t.touchingHazard && t.reaction.burning>0 && contacts.Hazard,"огонь из сетки мира");
            e.ops.Clear(hot);
            e.ops.Create(hot,reg.surfaces.water,1);
            for(int step=0;step<12;step++)contacts.Update(1f/60);
            Check(!t.touchingHazard && !t.BurningNear((Vector3)flame*vs+Vector3.one*(vs*.5f),vs*.42f),
                "локальное тушение водой");
            log.AppendLine("PASS Покровы • контакт с миром, смена меша, поведение и возврат к бою");
#if UNITY_EDITOR
            if(measure)
            {
                // Isolate simulation from the separate mesh budget. All water
                // stays in a disposable fixture, no contacts with the live scene.
                t.onCoating=_=>{};
                for(int y=4;y<22;y++)for(int x=19;x<29;x++)for(int z=19;z<29;z++)
                    e.ops.Create(e.w.Idx(x,y,z),reg.surfaces.water,1);
                for(int step=0;step<16;step++)contacts.Update(.1f);
                var elapsed=new double[31];
                var timer=new System.Diagnostics.Stopwatch();
                for(int step=0;step<elapsed.Length;step++)
                {
                    timer.Restart();
                    contacts.Update(.1f);
                    elapsed[step]=timer.Elapsed.TotalMilliseconds;
                }
                Array.Sort(elapsed);
                log.AppendLine($"COATING wet {t.reaction.soaked} • 100 ms game time, median {elapsed[15]:F3} ms, p95 {elapsed[29]:F3} ms");
            }
#endif
        }
        finally{b.Dispose();}
    }

#if UNITY_EDITOR
    static bool measure;
    const string Key="TissueReactionTests.Play";
    [UnityEditor.InitializeOnLoadMethod]
    static void Install()
    {
        UnityEditor.EditorApplication.playModeStateChanged+=state=>
        {
            if(state!=UnityEditor.PlayModeStateChange.EnteredPlayMode || !UnityEditor.SessionState.GetBool(Key,false))return;
            UnityEditor.SessionState.SetBool(Key,false);
            try
            {
                var lib=UnityEditor.AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
                var log=new StringBuilder();
                measure=true;
                Run(lib,log);
                measure=false;
                Debug.Log(log.ToString());
                log.Clear();
                TissueTests.Run(log);
                TissueTests.Range(lib,log);
                ActorTests.Run(log);
                Debug.Log(log.ToString());
                UnityEditor.EditorApplication.Exit(0);
            }
            catch(Exception e){Debug.LogException(e);UnityEditor.EditorApplication.Exit(1);}
        };
    }

    public static void Batch()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        UnityEditor.SessionState.SetBool(Key,true);
        UnityEditor.EditorApplication.EnterPlaymode();
    }
#endif
}

internal sealed partial class VillagePopulation
{
    internal void CheckMaterialResponse(PlayerController b,ActorContact contact)
    {
        var c=new Creature {kind=Species.Human,body=b,life=b.life,position=b.pos,charge=1};
        var t=b.life.tissue;
        c.profile=new CreatureProfile(c.kind,1);
        t.touchingHazard=true;t.hazardPoint=b.pos+Vector3.right;
        TissueReactionTests.Check(ReactToMaterial(c,.1f) && c.tactics.action==Intent.EscapeMaterial &&
            c.tactics.point.x<b.pos.x && c.charge==0,"отход от источника");
        t.touchingHazard=false;
        TissueReactionTests.Check(ReactToMaterial(c,.1f) && c.tactics.action==Intent.Extinguish,"приоритет тушения");
        for(int i=0;i<15;i++){contact.Update(.1f);ReactToMaterial(c,.1f);}
        TissueReactionTests.Check(t.reaction.burning==0 && c.tactics.action==Intent.Idle && !t.smother,"конец тушения");
        var goal=c.position+Vector3.right;
        var saved=t.reaction;
        t.reaction.load=1;
        RifleMove(c,8,true,false,ref goal);
        TissueReactionTests.Check(c.intent==Intent.Hold && goal==c.position,"промокший стрелок удерживает позицию");
        t.reaction=saved;
    }
}
