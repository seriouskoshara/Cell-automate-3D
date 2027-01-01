#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEngine;
using UnityEditor;
using VillageAppearance;
using Object=UnityEngine.Object;

public static class ResidentTests
{
    static int[] Volumes(BlockModel model)
    {
        var result=new int[256];
        foreach(var b in model.blocks)
        {
            int side=16/b.divisions;
            result[b.materialId]+=side*side*side;
        }
        return result;
    }

    static void Check(bool ok,string detail)
    {
        if(!ok)throw new InvalidOperationException(detail);
    }

    [MenuItem("Tools/Cell Automate 3D/Проверить генератор жителей")]
    public static void Run()
    {
        var library=AssetDatabase.LoadAssetAtPath<MaterialLibrary>("Assets/MaterialLibrary.asset");
        var template=AssetDatabase.LoadAssetAtPath<BlockModel>("Assets/Механик 3.asset");
        int blocks=template.blocks.Count;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var report=new System.Text.StringBuilder();
        VillagePopulation.CheckBaseline(report);
        VillagePopulation.CheckProfiles(report);
        for(int i=0;i<6;i++)
        {
            var look=ResidentLook.Generate(777,i+1,(ResidentLook.Build)i,58);
            int[] standard=null;
            for(int offset=-5;offset<=5;offset++)
            {
                look.heightOffset=offset;
                var m=ResidentModel.Create(look,default,template);
                try
                {
                    var box=BlockModelActor.ModelBounds(m);
                    Check(box.min.y==0 && box.max.y*16==look.Height,look.build+" height "+offset+" "+box);
                    Check(m.parts.Count==14 && m.rig.enabled && m.rig.leftLeg.Valid(m) && m.rig.rightArm.Valid(m) &&
                        m.rig.MainPoint(m)!=null && m.blocks.Select(b=>b.partId).Distinct().Count()==14,"Жесты и суставы");
                    var volumes=Volumes(m);
                    Check(volumes.Skip(55).Take(11).All(n=>n>0),"Внутренние зоны");
                    if(offset==0)standard=volumes;
                    if(offset!=0)continue;
                    var obj=new GameObject("Resident check");
                    try
                    {
                        var actor=obj.AddComponent<BlockModelActor>();
                        actor.model=m;actor.startClip=m.idleClip;actor.Rebuild();
                        actor.PrepareRig(.017f,Vector3.forward*.03f,true,false,0,null);
                        actor.Play(m.walkClip);
                        var surfaces=obj.GetComponentsInChildren<MeshFilter>();
                        Check(surfaces.Length>=14 && surfaces.All(s=>s.sharedMesh.vertexCount>0),"Меши");
                        var saved=actor.TakeSurfaces();
                        Check(saved.Count==14,"Все части жителя сохранены");
                        actor.Rebuild(saved,null,false);
                        foreach(var entry in saved)
                        {
                            Check(actor.Surfaces[entry.Key].sharedMesh==entry.Value,"Потеря меша при возврате");
                            var reference=BlockModelMesh.Build(m,entry.Key,out _);
                            try
                            {
                                Check(reference.vertices.SequenceEqual(entry.Value.vertices) &&
                                    reference.triangles.SequenceEqual(entry.Value.triangles) &&
                                    reference.colors32.SequenceEqual(entry.Value.colors32),"Геометрия после группировки");
                            }
                            finally {Object.DestroyImmediate(reference);}
                        }
                        if(i==0)
                        {
                            var shared=new System.Collections.Generic.Dictionary<(BlockModel,int),Mesh>();
                            try
                            {
                                actor.Rebuild(null,shared,true);
                                int part=saved.Keys.First();
                                var sharedPart=shared[(m,part)];
                                actor.RefreshMaterial(part);
                                Check(sharedPart && actor.Surfaces[part].sharedMesh!=sharedPart,"Отделение личного материала");
                                actor.Rebuild(null,shared,true);
                                Check(sharedPart && actor.Surfaces[part].sharedMesh==sharedPart,"Общая сетка после пересборки");
                            }
                            finally
                            {
                                actor.Rebuild();
                                foreach(var mesh in shared.Values) ResidentModel.Free(mesh);
                            }
                        }
                        surfaces=obj.GetComponentsInChildren<MeshFilter>();
                        Debug.Log($"Resident {look.build} cubes {m.blocks.Count} triangles {surfaces.Sum(s=>s.sharedMesh.GetIndexCount(0)/3)}");
                    }
                    finally{Object.DestroyImmediate(obj);}
                }
                finally{ResidentModel.Release(m);}
            }
            look.heightOffset=0;
            var morph=ResidentMorph.Preview(look,null,2,2);
            var changed=ResidentModel.Create(look,morph,template);
            try
            {
                int[] grown=Volumes(changed);
                Check(BlockModelActor.ModelBounds(changed).max.y*16==look.Height+morph.extra&&morph.extra>0,"Длина ног");
                Check(grown[58]>standard[58]&&grown[59]>standard[59],"Объём лёгких "+look.build);
                Check(grown[60]==standard[60] && grown[57]==standard[57],"Сердце и мозг "+look.build);
            }
            finally{ResidentModel.Release(changed);}
        }
        // A non-aligned plane splits only the cubes it crosses, including organs.
        var vasily=ResidentLook.Generate(777,8,ResidentLook.Build.М3,64);
        var cut=ResidentModel.Create(vasily,default,template);
        try
        {
            var full=Volumes(cut);
            var section=new ResidentSection();
            section.Cut(cut,0,1);
            var half=Volumes(cut);
            Check(section.total.SequenceEqual(full) && section.retained.SequenceEqual(half),
                "Объём среза");
            Check(cut.blocks.All(b=>b.Box.max.x<=1/16f) && section.removed.All(b=>b.min.x>=1/16f),
                "Плоскость на 1/16");
            Check(half[60]>0 && half[60]<full[60] && half[58]>0 && half[59]==0,"Границы органов");
            cut.blocks.AddRange(section.removed);
            Check(full.SequenceEqual(Volumes(cut)),"Сохранение объёма");
        }
        finally{ResidentModel.Release(cut);}
        for(int i=0;i<6;i++)
        {
            var look=ResidentLook.Generate(777,9,(ResidentLook.Build)i,45);
            for(int j=0;j<12;j++)
            {
                var other=ResidentLook.Generate(777,9,look.build,45,null,j);
                Check(other.heightOffset==look.heightOffset,"Рост после смены варианта");
                other.heightOffset=5;
                var m=ResidentModel.Create(other,ResidentMorph.Preview(other,null,15,15),template);
                try
                {
                    var bounds=BlockModelActor.ModelBounds(m);
                    Check(bounds.max.y<=17 && bounds.min.y==0 && Volumes(m).Skip(55).Take(11).All(n=>n>0),
                        "Предельные размеры "+other.build);
                }
                finally{ResidentModel.Release(m);}
            }
        }
        Debug.Log("PASS Resident exact section, volume, 72 wardrobe variants at maximum growth");
        Check(blocks==template.blocks.Count,"Изменение общей модели");
        Debug.Log("PASS Resident 66 heights and six rigs in "+watch.ElapsedMilliseconds+" ms");
        var shape=new BodyShape(18);
        var msg=BodyShape.Describe(18,3,MorphBinding.Compile(null),k=>2);
        Check(shape.Accept(msg)&&!shape.Accept(msg),"Повтор");
        msg.revision=1;Check(!shape.Accept(msg),"Устаревший снимок");
        msg.revision=4;msg.changes[2].target="missing";
        try { shape.Accept(msg);throw new InvalidOperationException("Ошибка цели"); }catch(ArgumentException){}
        Check(shape.Revision==3,"Атомарность");
        using var catalog=new HouseCatalog(library,null);
        var plan=new VillagePlan(catalog,library,777,false,55,settings:new VillageCatalog{controlStreet=true});
        using var p=new VillagePopulation(plan,.25f);
        var player=p.ReadRoster().Single(r=>r.id==0);
        Check(player.lot==0 && player.look.Equals(p.residents[0].look) && player.name!="Герой" &&
            player.look.BaseHeight==12*16 && !p.all.Any(c=>c.root==0),"Житель игрока и отсутствие двойника");
        Check(VillagePopulation.PlayerResident(plan,.25f).look.Equals(player.look),"Игрок без активных NPC");
        var people=p.all.Where(c=>c.Person).ToArray();
        Check(people.Length>4 && people.All(c=>c.resident.hasLook && Mathf.Abs(c.height-c.profile.height)<=.376f &&
            Mathf.Approximately(c.height,c.resident.look.Height*1.2f/16f) && c.height<=HouseLayout.DoorHeight),"Рост в деревне");
        Check(people.GroupBy(c=>c.profile.height).All(g=>g.Select(c=>c.height).Distinct().Count()>1),"Разброс роста");
        var mother=people.Single(c=>c.name=="Мария").resident;
        foreach(var c in people.Where(c=>c.name=="Анна" || c.name=="Пётр"))
        {
            var inherited=c.resident.look;
            inherited.Inherit(mother.look,mother.signature);
            Check(inherited.Equals(c.resident.look),"Наследование");
        }
        var original=people.Select(c=>c.resident.look).ToArray();
        var customized=mother.look;
        customized.heightOffset=-5;
        customized.hair=ResidentLook.Hair.Каре;
        customized.upper=ResidentLook.Fabric.Песочный;
        var settings=new VillageCatalog {controlStreet=true,appearances=new[] {
            new ResidentAssignment{seed=777,controlStreet=true,id=mother.id,look=customized},
            new ResidentAssignment{seed=777,controlStreet=true,id=0,look=player.look}
        }};
        var editedPlan=new VillagePlan(catalog,library,777,false,55,settings:settings);
        settings.appearances[0]=default;
        using(var modified=new VillagePopulation(editedPlan,.25f))
        {
            var result=modified.ReadRoster().Single(r=>r.id==mother.id);
            Check(result.assigned && result.look.Equals(customized),"Облик из настроек мира");
            Check(modified.residents[0].assigned,"Закрепление игрока в редакторе жителей");
        }
        using var replay=new VillagePopulation(plan,.25f);
        Check(original.SequenceEqual(replay.all.Where(c=>c.Person).Select(c=>c.resident.look)),"Повторяемость");
        p.Configure(new EvolutionSettings {pool=new[]{Mutation.Haste},mutationChance=1,division=0,perLevel=0});
        p.Mutate(1);
        Check(people.All(c=>c.morph.extra>0 && c.body==null),"Изменения дальних");
        p.Configure(new EvolutionSettings {pool=new[]{Mutation.Vitality},mutationChance=1,division=1,perLevel=0});
        p.Mutate(2);
        foreach(var c in people)
        {
            var pair=p.all.Where(k=>k.parent==c.id).ToArray();
            Check(pair.Length==2&&pair.All(k=>k.resident.look.Equals(c.resident.look)&&k.height==c.height &&
                k.shape.ActorId==k.id && k.shape!=c.shape && k.morph.lungs>0),"Деление");
        }
        Debug.Log("PASS Resident population "+people.Length+" residents, inheritance, mutation, division");
    }
}
#endif
