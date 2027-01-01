#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using M=GrowthBody;

// Run directly in the editor or via -executeMethod OrganismTests.Run.
public static class OrganismTests
{
    static void Check(bool ok,string detail)
    {
        if(!ok)throw new InvalidOperationException("Сборщик организма · "+detail);
    }

    [MenuItem("Tools/Cell Automate 3D/Проверить сборку организма")]
    public static void Run()
    {
        foreach(ResidentLook.Build build in Enum.GetValues(typeof(ResidentLook.Build)))
        {
            var look=ResidentLook.Generate(777,1,build,55);
            var model=ResidentModel.Create(look);
            try
            {
                Check(model.anatomyShell && model.parts.Count==14,"суставы "+build);
                var kit=ResidentKit.For(look);
                var skeleton=new System.Collections.Generic.List<BlockModel.Part>(model.parts);
                var draft=System.Threading.Tasks.Task.Run(()=>
                    new GrowthBody(ResidentModel.PrepareDetached(kit,look,default),skeleton)).GetAwaiter().GetResult();
                Check(GrowthSeries.Digest(draft)==GrowthSeries.Digest(new GrowthBody(model)),
                    "анатомия фоновой сборки "+build);
                var detached=GrowthBody.Detached(model,true);
                Check(GrowthSeries.Digest(draft)==GrowthSeries.Digest(System.Threading.Tasks.Task.Run(detached).GetAwaiter().GetResult()),
                    "снимок фоновой сборки "+build);
                CheckSurface(model,14);
                CheckSurface(model,10);
                var regions=model.blocks.ToLookup(b=>b.partId,b=>b.materialId);
                foreach(int limb in new[]{1,2,3,4,6,7,10,11})
                {
                    var cells=regions[limb].ToHashSet();
                    Check(cells.Contains(56) && cells.Contains(M.Muscle) && cells.Contains(M.Tendon) &&
                        cells.Contains(M.Fat),build+" ткани #"+limb);
                }
                Check(model.blocks.All(b=>b.min*16==(Vector3)Vector3Int.RoundToInt(b.min*16) &&
                    b.divisions>0 && 16%b.divisions==0 && model.library.materials[b.materialId].id==b.materialId),
                    "сетка и палитра "+build);
                var source=new M(model);
                ulong before=GrowthSeries.Digest(source);
                var signal=GrowthEvent.Signal("Leg",777,1,1,100,14,GrowthError.None);
                signal.direction=2;signal.control=100;
                var partial=GrowthRun.Apply(source,signal.Copy(),6);
                Check(partial.nodes.Values.Any(n=>n.id>=32 && !n.mature),"промежуточный рост "+build);
                var result=GrowthRun.Apply(source,signal.Copy());
                GrowthSeries.Validate(result);
                var tissue=result.blocks.Where(b=>b.partId>=32).Select(b=>b.materialId).ToHashSet();
                Check(new[]{M.Bone,M.Skin,M.Muscle,M.Fat,M.Tendon}.All(tissue.Contains),"ткани прироста "+build);
                Check(before==GrowthSeries.Digest(source),"исходное тело изменилось");
                Check(GrowthSeries.Digest(result)==GrowthSeries.Digest(GrowthRun.Apply(source,signal.Copy())),"повтор "+build);
                Check(GrowthSeries.Digest(result)==GrowthSeries.Digest(GrowthSnapshot.Unpack(GrowthSnapshot.Pack(result))),"снимок "+build);
                if(build==ResidentLook.Build.М2)
                {
                    VillagePopulation.CheckBodyMaterials(model);
                    CheckBack(model);
                }
            }
            finally{ResidentModel.Release(model);}
        }
        ToolGraftTests.Run();
        GrowthAnchorTests.Run();
        Debug.Log("PASS Organism • 6 builds, tissues, replay, snapshots, 4 dorsal legs, shell, rig and fusion");
    }

    static void CheckSurface(BlockModel model,int id)
    {
        var builder=new ResidentSurface();
        builder.SetPalette(model);
        var input=new ResidentSurface.PartInput(model,id);
        var blocks=model.blocks.FindAll(b=>b.partId==id);
        var task=System.Threading.Tasks.Task.Run(()=>builder.Prepare(input,blocks,out _));
        Check(ResidentSurface.TryBuild(model,id,out var expected,out _),"обычная оболочка");
        Mesh actual=null;
        try
        {
            Check(task.GetAwaiter().GetResult(),"фоновая оболочка");
            actual=builder.Upload(model.name,id);
            Check(expected && actual.vertices.SequenceEqual(expected.vertices) &&
                actual.triangles.SequenceEqual(expected.triangles) && actual.normals.SequenceEqual(expected.normals) &&
                actual.colors32.SequenceEqual(expected.colors32) && actual.uv.SequenceEqual(expected.uv) &&
                actual.uv2.SequenceEqual(expected.uv2) && actual.boneWeights.SequenceEqual(expected.boneWeights),
                "совпадение геометрии, окраски и весов #"+id);
        }
        finally { ResidentModel.Free(actual);ResidentModel.Free(expected); }
    }

    static void CheckBack(BlockModel source)
    {
        var body=M2Anatomy.Original(source);
        var legs=body.nodes.Values.Where(n=>n.kind==GrowthKind.Leg && n.parent==14).ToArray();
        Check(legs.Length==4 && body.nodes.Values.Count(n=>n.foot && n.id>=32 && n.Works)==4,"четыре опоры М2");
        var model=body.Materialize(source);
        var obj=new GameObject("Проверка оболочки");
        var baked=new Mesh();
        try
        {
            var actor=obj.AddComponent<BlockModelActor>();
            actor.model=model;actor.Rebuild();
            foreach(int id in new[]{1,2})
            {
                var thigh=actor.Surfaces[id].GetComponent<SkinnedMeshRenderer>();
                Check(thigh && thigh.bones[1]==actor.Joint(14) &&
                    thigh.sharedMesh.boneWeights.Any(w=>w.boneIndex0==1 && w.weight0>.95f),
                    "крепление бедра к тазу");
            }
            foreach(var leg in legs)
            {
                var knee=body.nodes.Values.Single(n=>n.parent==leg.id && n.kind==GrowthKind.Shin);
                var surface=actor.Surfaces[knee.id];
                var skin=surface.GetComponent<SkinnedMeshRenderer>();
                Check(skin && skin.bones[1]==actor.Joint(leg.id),"связь колена со спинной ногой");
                actor.Joint(knee.id).localRotation=Quaternion.Euler(34,0,0);
                skin.BakeMesh(baked);
                Check(baked.vertexCount==surface.sharedMesh.vertexCount && baked.vertices.All(p=>p.sqrMagnitude<10000),
                    "деформация колена");
                Check(!baked.vertices.SequenceEqual(surface.sharedMesh.vertices),"сгиб колена");
            }
            var part=legs[0].id;
            body.Sever(part);
            Check(!body.Usable(part),"отделение");
            var repair=GrowthRun.Apply(body,GrowthEvent.Signal("Regrow",1,1,2,100,part,GrowthError.None));
            Check(repair.Usable(part),"восстановление");
        }
        finally{ResidentModel.Free(baked);ResidentModel.Free(obj);ResidentModel.Release(model);}
    }
}
#endif
