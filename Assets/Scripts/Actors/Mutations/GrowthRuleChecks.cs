#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using K=GrowthKind;

public static partial class GrowthChecks
{
    // One whole-catalogue sweep with replay on every native skeleton.
    // Unlike Matrix this covers animals as well as all six human builds.
    public static void AnatomyMatrix()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException("Только пакетный запуск");
        var bodies=new List<GrowthBody>(GrowthSeries.Actors(777));
        foreach(var kind in new[]{Species.Dog,Species.Crow})
        {
            var animal=AnimalModel.Create(kind);
            try{bodies.Add(new GrowthBody(animal,false));}
            finally{ResidentModel.Release(animal);}
        }
        var catalogue=GrowthCatalog.all;
        var rows=new string[bodies.Count*catalogue.Length+1];
        rows[0]="body;program;result;error;part;added;parts;details";
        Parallel.For(0,rows.Length-1,new ParallelOptions{MaxDegreeOfParallelism=6},i=>
        {
            var r=catalogue[i%catalogue.Length];
            int index=i/catalogue.Length;
            var b=bodies[index];
            string key=(index<6?((ResidentLook.Build)index).ToString():index==6?"Dog":"Crow")+";"+r.id;
            try
            {
                if(r.kind==K.Regrow){b=b.Copy();b.Sever(index==7?7:13);}
                Check(r.Allowed(b.human,0) && GrowthRun.HasTarget(b,r,0,0),"Недоступная программа при H = 0");
                var e=GrowthEvent.Signal(r.id,782+index,i,4,0);
                if(r.id is "Graft" or "Merge")
                    GrowthRun.Offer(e,bodies[b.human?1:index],2,r.id=="Merge"?0:index==7?7:13);
                var result=GrowthRun.Apply(b,e);
                GrowthSeries.Validate(result);
                Check(result.tick>0,result.status);
                var replay=GrowthRun.Apply(b,e.Copy());
                Check(GrowthSeries.Digest(replay)==GrowthSeries.Digest(result) && result.tick==replay.tick,"Повтор");
                rows[i+1]=$"{key};ok;{e.error};{e.part};{result.added};{result.nodes.Count-b.nodes.Count};{result.status}";
            }
            catch(Exception ex){rows[i+1]=key+";FAIL;;;;;"+ex.Message;}
        });
        Directory.CreateDirectory("Logs");
        File.WriteAllLines("Logs/GrowthAnatomy.csv",rows);
        int failures=Array.FindAll(rows,row=>row.Contains(";FAIL;")).Length;
        int denied=Array.FindAll(rows,row=>row.Contains(";denied;")).Length;
        Debug.Log($"Growth anatomy matrix {rows.Length-1}, denied {denied}, failed {failures}");
        if(failures>0)UnityEditor.EditorApplication.Exit(1);
        else Focused();
    }

    static void RuleChecks(GrowthBody start,GrowthBody dog)
    {
        GrowthEvent Signal(string id,int part=0,GrowthError error=GrowthError.None)=>
            GrowthEvent.Signal(id,777,1,1,0,part,error);
        GrowthBody Apply(GrowthBody b,string id,int part=0,GrowthError error=GrowthError.None)=>
            GrowthRun.Apply(b,Signal(id,part,error));
        int Count(GrowthBody b,K kind)
        {
            int count=0;
            foreach(var p in b.nodes.Values)if(p.present && p.kind==kind)count++;
            return count;
        }
        bool Material(GrowthBody b,int mat)=>b.blocks.Exists(x=>x.partId>=32 && x.materialId==mat);
        var cluster=Signal("Eyes",5,GrowthError.Repeat);
        cluster.branches=8;
        var eyes=GrowthRun.Apply(start,cluster);
        Check(Count(eyes,K.Eye)==3,"Группа глаз должна остаться тройкой");
        var leg=GrowthCatalog.byId["Leg"];
        foreach(var r in GrowthCatalog.all)
            Check(r.Allowed(true,25) && r.Allowed(false,25),"Закрытая программа при H = 25 · "+r.id);
        var cover=GrowthEvent.Signal("Skin",777,1,1,25,14,GrowthError.Substitute);
        Check(Material(GrowthRun.Apply(start,cover),14),"Подмена при H = 25");
        cover.before=26;
        Check(!Material(GrowthRun.Apply(start,cover),14),"Подмена при H = 26");
        Check(!GrowthRun.HasTarget(eyes,leg,32,26) && GrowthRun.HasTarget(eyes,leg,32,25),
            "Порог роста на органе");
        Check(Apply(eyes,"Spike",32).Usable(eyes.next),"Ветвь на выросшем глазу");
        var roots=new HashSet<Vector3>();
        var many=start;
        for(int i=1;i<=6;i++)
        {
            var e=GrowthEvent.Signal("Leg",851,1,i,100,14,GrowthError.None);
            int next=many.next;
            many=GrowthRun.Apply(many,e);
            Check(many.Usable(next) && roots.Add(many.nodes[next].pivot),"Свободное крепление ноги "+i);
        }
        Check(Count(many,K.Leg)==6,"Количество ног ограничено");
        var regrowth=start.Copy();regrowth.Sever(13);
        Check(Apply(regrowth,"Regrow").Usable(13),"Автоматический выбор утраченной кисти при H = 0");
        foreach(var id in new[]{"Wing","Heart","Shell","Leg","Ribs"})
            Check(Apply(start,id,5,GrowthError.Position).tick>0,"Нестандартное крепление · "+id);
        var facet=Apply(start,"Facet",5,GrowthError.Branch);
        Check(Count(facet,K.Eye)==2 && Material(facet,9),"Пара фасеточных глаз");
        var replace=Apply(start,"Eye",5);replace.Sever(32);
        replace=Apply(replace,"Eyes",5);
        Check(Count(replace,K.Eye)==3 && Apply(replace,"Rejoin",32).Usable(32),"Возвращение глаза при наличии новых");
        var merge=Signal("Merge",14);
        GrowthRun.Offer(merge,facet,2,0);
        Check(Count(GrowthRun.Apply(eyes,merge),K.Eye)==5,"Сохранение глаз донора");
        var onArm=Apply(start,"Eye",4);
        var lostArm=onArm.Copy();lostArm.Sever(4);
        var withReplacement=Apply(lostArm,"Eye",5);
        var armBack=Apply(withReplacement,"Rejoin",4);
        Check(withReplacement.tick>0 && armBack.Usable(4) && armBack.Usable(32) && Count(armBack,K.Eye)==2,
            "Рука должна вернуться со своим глазом");
        var survivingPair=facet.Copy();survivingPair.Sever(32);
        Check(Apply(survivingPair,"Rejoin",32).Usable(32),"Восстановление части той же пары");
        var combined=Signal("Merge",14);
        GrowthRun.Offer(combined,start,2,0);
        var joined=GrowthRun.Apply(start,combined);
        Check(joined.tick>0 && GrowthRun.HasTarget(joined,combined.Rule),"Повторное слияние");
        var crow=AnimalModel.Create(Species.Crow);
        try
        {
            var disc=Apply(new GrowthBody(crow,false),"Feed",10);
            Check(disc.Usable(10) && disc.Usable(32) && disc.nodes[32].mouth,"Питающий диск на лапе ворона");
        }
        finally{ResidentModel.Release(crow);}
        var jaw=Apply(start,"Croc",5);
        Check(Material(jaw,GrowthBody.Muscle) && Material(jaw,GrowthBody.Enamel) &&
            Material(jaw,GrowthBody.Bone) && Material(jaw,GrowthBody.Gum),"Ткани челюсти");
        Check(GrowthRun.HasTarget(jaw,GrowthCatalog.byId["Jaw"],5),"Двойная пасть");
        foreach(var r in GrowthCatalog.all)
        {
            if(r.kind is not (K.Jaw or K.Mouth))continue;
            var bite=Apply(start,r.id,r.part);
            Check(Material(bite,GrowthBody.Muscle) && bite.nodes[32].mouth,"Смыкание · "+r.id);
            if(r.id=="Beak")Check(Material(bite,GrowthBody.Bone) && !Material(bite,GrowthBody.Enamel) &&
                Count(bite,K.Jaw)==2,"Две створки клюва без зубов");
        }
        var armor=Apply(start,"Ribs",11);
        Check(armor.Usable(32) && armor.nodes[32].armor>0 && Material(armor,GrowthBody.Bone) &&
            armor.nodes[32].bounds.size.y<start.nodes[11].bounds.size.y,"Наруч между суставами");
        var fur=Apply(start,"Skin",14,GrowthError.Substitute);
        Check(Material(fur,14) && Material(fur,16) && fur.nodes[32].armor<.12f &&
            GrowthEffects.Read(fur,GrowthMotor.Assess(fur),.25f,false).insulation>0,"Тепло и защита меха");
        Check(GrowthSeries.Digest(GrowthSnapshot.Unpack(GrowthSnapshot.Pack(fur)))==GrowthSeries.Digest(fur),"Материал снимка");
        foreach(var basis in new[]{start,dog,eyes})
        {
            int head=basis.human?5:AnimalModel.Head;
            var before=EyeCells(basis);
            var e=Signal("Skull",head,GrowthError.Merge);
            e.offsetY=4;e.direction=1;
            var after=GrowthRun.Apply(basis,e);
            Check(before.Count>0 && before.SetEquals(EyeCells(after)),"Потеря глаз при срастании");
        }
        var wound=eyes.Copy();wound.Sever(13);
        var wander=Signal("Wander",13);wander.anchor=32;
        Check(GrowthRun.Apply(wound,wander).tick>0,"Перенос кисти на глаз");
        var graft=Signal("Graft",13);graft.anchor=32;
        GrowthRun.Offer(graft,start,2,13);
        Check(GrowthRun.Apply(wound,graft).tick>0,"Пересадка на глаз");
        var settings=new GrowthTuning{support=100,grip=100,combo=100,lowH=0,highH=0};
        var feet=start.Copy();feet.Sever(1);feet.Sever(2);
        var arms=start.Copy();arms.Sever(3);arms.Sever(4);
        foreach(var b in new[]{feet,arms})
        {
            var e=GrowthRun.Draw(b,777,1,1,0,settings);
            Check(e.recipe=="Regrow" && e.part==(b==feet?1:3) && e.control==settings.coordination,"Компенсация утраты");
            var motor=GrowthMotor.Assess(GrowthRun.Apply(b,e));
            Check(b==feet?motor.supports>0:motor.gripQuality>.32f,"Фактическая опора / хват");
        }
        settings.support=settings.grip=0;
        var wings=Apply(start,"Wings",14,GrowthError.Repeat);
        Check(Count(wings,K.Wing)==2 && Count(Apply(wings,"Wing",14),K.Wing)==3,"Третье крыло");
        var combo=GrowthRun.Draw(wings,777,1,2,0,settings);
        Check(combo.recipe is "Air" or "Light" or "Plume" or "BirdLeg","Сочетание с крыльями");
        Check(combo.part==0,"Сочетание привязано к первой подходящей части при низкой человечности");
        var branched=GrowthRun.Apply(dog,GrowthEvent.Signal("Neck",777,1,1,0,5,GrowthError.None));
        foreach(int cycle in new[]{8,9,10})
        {
            var head=GrowthEvent.Signal("Head",777,1,cycle,0,32);
            var earlier=branched;
            branched=GrowthRun.Apply(earlier,head);
            Check(branched.tick>0 && branched.Usable(32) && Count(branched,K.Head)==cycle-7,
                $"Повторный рост головы на шее · {cycle} · {branched.status} · {head.siteAttempt}");
            Check(GrowthSeries.Digest(branched)==GrowthSeries.Digest(GrowthRun.Apply(earlier,head.Copy())),
                "Повтор выбора места на занятой шее");
        }
        settings.lowH=settings.substitution=100;
        Check(GrowthEvent.Signal("Skin",777,1,1,0,tuning:settings).error==GrowthError.Substitute,"Шанс подмены");
        int total=0,bad=0;
        var unique=new HashSet<string>();
        foreach(var basis in new[]{start,dog})
        for(int seed=777;seed<781;seed++)
        {
            var b=basis;
            for(int i=1;i<=12;i++)
            {
                var e=GrowthRun.Draw(b,seed,1,i,0,GrowthTuning.Default,village:true);
                Check(e!=null && GrowthRun.HasTarget(b,e.Rule,e.part,e.before),"Нет подходящего импульса");
                var result=GrowthRun.Apply(b,e);
                Check(result.tick>0,$"Отказ · {seed}, цикл {i}, часть {e.part} · {e.recipe} · {result.status}");
                GrowthSeries.Validate(result);
                Check(GrowthSeries.Digest(result)==GrowthSeries.Digest(GrowthRun.Apply(b,e.Copy())),"Повтор · "+e.recipe);
                if(e.error!=GrowthError.None)bad++;
                total++;unique.Add(e.recipe);b=result;
            }
        }
        Debug.Log($"Growth rules PASS {total} steps, {unique.Count} programs, {bad} deviations");
    }

    static HashSet<(int,int,Vector3Int)> EyeCells(GrowthBody b)
    {
        var cells=new HashSet<(int,int,Vector3Int)>();
        foreach(var block in b.blocks)if(b.EyeCell(block.partId,block.materialId))
        {
            int w=16/block.divisions;
            for(int x=0;x<w;x++)for(int y=0;y<w;y++)for(int z=0;z<w;z++)
                cells.Add((block.partId,block.materialId,Vector3Int.RoundToInt(block.min*16)+new Vector3Int(x,y,z)));
        }
        return cells;
    }
}
#endif
