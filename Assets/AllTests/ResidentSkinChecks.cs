#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

// Compare the same rest pose and camera with the detailed and in-game builders.
// Run with -executeMethod ResidentSkinChecks.Run -quit -force-d3d11.
public static class ResidentSkinChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException("Оболочка персонажа · "+message);
    }

    public static void Run()
    {
        var original=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        var grown=M2Anatomy.Original(original);
        var mutant=grown.Materialize(original,live:true);
        var dog=AnimalModel.Create(Species.Dog);
        try
        {
            CheckCavity(original);
            Validate(original,"human",null);
            Check(ReferenceEquals(grown.blocks,mutant.blocks) && !ReferenceEquals(original.blocks,mutant.blocks) &&
                !ReferenceEquals(original.rig,mutant.rig) && !ReferenceEquals(original.GetPart(3),mutant.GetPart(3)),
                "собственность живой модели");
            Validate(mutant,"mutant",grown);
            var published=mutant.blocks.ToArray();
            grown.Sever(3);
            Check(!ReferenceEquals(grown.blocks,mutant.blocks) && grown.blocks.Count<published.Length &&
                published.SequenceEqual(mutant.blocks),"неизменность модели после отсечения");
            Validate(dog,"dog",null);
            Debug.Log("Resident skin PASS");
        }
        finally
        {
            ResidentModel.Release(original);
            ResidentModel.Release(mutant);
            ResidentModel.Release(dog);
        }
    }

    static void CheckCavity(BlockModel model)
    {
        // A two-voxel wall separates the outer skin from the empty core.
        // Opening a channel has to expose the inside again.
        var blocks=new List<BlockModel.Block>();
        for(int z=0;z<20;z++)for(int y=0;y<20;y++)for(int x=0;x<20;x++)
        {
            if(x>=2 && x<18 && y>=2 && y<18 && z>=2 && z<18)continue;
            blocks.Add(new BlockModel.Block{min=new Vector3(x-10,y-10,z-10)/16,
                partId=14,materialId=z==0?22:z==1?56:1,divisions=16});
        }
        var closed=BlockModelMesh.Build(model,14,out _,null,blocks,game:true);
        blocks.RemoveAll(b=>b.min.z<-.5f && b.min.x>=-.125f && b.min.x<.125f &&
            b.min.y>=-.125f && b.min.y<.125f);
        var open=BlockModelMesh.Build(model,14,out _,null,blocks,game:true);
        try
        {
            Check(closed.GetIndexCount(0)==6*10*10*6,"закрытая полость");
            Check(open.GetIndexCount(0)>closed.GetIndexCount(0)*1.4f,"открытая полость");
            var marks=new BodyScars();
            for(int z=-10;z<=-9;z++)for(int x=-2;x<2;x++)for(int y=-2;y<2;y++)
                marks.Remember(14,new Vector3Int(x,y,z));
            CheckRim(model,blocks,marks,open);
            Debug.Log($"CAVITY closed/open triangles {closed.GetIndexCount(0)/3}/{open.GetIndexCount(0)/3}");
        }
        finally{ResidentModel.Free(closed);ResidentModel.Free(open);}
    }

    static void CheckRim(BlockModel model,List<BlockModel.Block> blocks,BodyScars marks,Mesh unmarked)
    {
        int detail=0,compact=0;
        foreach(bool game in new[]{false,true})
        {
            Check(ResidentSurface.TryBuild(model,14,out var skin,out _,null,blocks,game,marks),"сборка кромки");
            try
            {
                var tint=skin.colors32;
                var uv=skin.uv;
                bool cloth=false,bone=false,lip=false,damp=false,dry=false;
                for(int i=0;i<tint.Length;i++)
                {
                    int material=Mathf.RoundToInt(uv[i].x);
                    cloth|=tint[i].a==0 && material==22;
                    bone|=tint[i].a==0 && material==56;
                    lip|=tint[i].a==128 && material==22;
                    damp|=tint[i].a is >128 and <255 && material==22;
                    dry|=tint[i].a==255 && material==22;
                    Check(tint[i].a is 0 or 128 or 255 || material==22,"пропитка только ткани");
                }
                Check(cloth && bone && lip,"сохранение кромки рубашки и скола кости");
                Check(damp && dry,"ограниченная пропитка рубашки по кромке");
                if(game)compact=(int)skin.GetIndexCount(0);else detail=(int)skin.GetIndexCount(0);
            }
            finally{ResidentModel.Free(skin);}
        }
        Check(compact>unmarked.GetIndexCount(0) && compact<detail,"повышение детализации только по краю");
    }

    static void Validate(BlockModel model,string name,GrowthBody anatomy)
    {
        var detailed=new ModelPreview();
        var game=new ModelPreview();
        var go=new GameObject(name);
        try
        {
            var actor=go.AddComponent<BlockModelActor>();
            actor.gameSkin=true;
            actor.model=model;
            actor.Rebuild();
            var groups=ResidentSurface.Group(model);
            int before=0,after=0;
            var contact=anatomy!=null?new GrowthContact(actor,anatomy):null;
            var rotate=Matrix4x4.Rotate(Quaternion.Euler(8,153,0));
            foreach(var part in model.parts)
            {
                var old=BlockModelMesh.Build(model,part.id,out _,null,groups[part.id]);
                if(!old)continue;
                if(contact!=null)
                {
                    var blocks=groups[part.id];
                    Check(contact.Unchanged(part.id,blocks),"порядок клеток");
                    var first=blocks[0];
                    var changed=first;changed.materialId++;
                    blocks[0]=changed;
                    Check(!contact.Unchanged(part.id,blocks),"подмена материала");
                    blocks[0]=first;
                }
                detailed.parts.Add((old,rotate));
                Check(actor.Surfaces.TryGetValue(part.id,out var f),"потеря части "+part.id);
                var mesh=f.sharedMesh;
                game.parts.Add((mesh,rotate));
                before+=old.vertexCount;after+=mesh.vertexCount;
                Check(mesh.vertexCount>0 && mesh.vertexCount<=old.vertexCount && mesh.bindposeCount==old.bindposeCount,
                    "число вершин и привязок "+part.id);
                Check(mesh.vertices.All(v=>v.sqrMagnitude<10000) &&
                    mesh.normals.All(n=>Mathf.Abs(n.sqrMagnitude-1)<.01f),"геометрия "+part.id);
                if(mesh.bindposeCount>0)
                    Check(mesh.boneWeights.Length==mesh.vertexCount && mesh.boneWeights.All(w=>
                        Mathf.Abs(w.weight0+w.weight1-1)<.001f && w.boneIndex0<3 && w.boneIndex1<3),"веса");
                // Match the runtime upload before skinning, rendering and wounding.
                mesh.UploadMeshData(true);
                Check(!mesh.isReadable,"лишняя копия сетки");
                if(mesh.bindposeCount>0)
                {
                    var skin=f.GetComponent<SkinnedMeshRenderer>();
                    var baked=new Mesh();
                    try
                    {
                        skin.BakeMesh(baked);
                        Check(baked.vertexCount==mesh.vertexCount && baked.vertices.All(v=>v.sqrMagnitude<10000),"деформация");
                    }
                    finally{ResidentModel.Free(baked);}
                }
            }
            Check(after<before*.6f,"слишком много вершин");
            if(SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                var frame=BlockModelActor.ModelBounds(model);
                frame.size=Vector3.one*frame.size.magnitude;
                var first=Capture(detailed,frame,name+"-detail");
                var second=Capture(game,frame,name+"-game");
                int union=0,overlap=0;
                for(int i=0;i<first.Length;i++)
                {
                    if(first[i].a>127 || second[i].a>127)union++;
                    if(first[i].a>127 && second[i].a>127)overlap++;
                }
                float ratio=overlap/(float)Math.Max(1,union);
                Debug.Log($"SILHOUETTE {name} IoU={ratio:F4} vertices={before}/{after}");
                Check(union>1000 && ratio>.95f,"силуэт "+name);
            }
            CheckPatch(actor,anatomy);
        }
        finally
        {
            foreach(var pair in detailed.parts)ResidentModel.Free(pair.mesh);
            detailed.Dispose();game.Dispose();ResidentModel.Free(go);
        }
    }

    static Color32[] Capture(ModelPreview view,Bounds frame,string name)
    {
        const int size=640;
        var old=RenderTexture.active;
        var image=new Texture2D(size,size,TextureFormat.RGBA32,false);
        try
        {
            RenderTexture.active=view.Render(size,size,frame:frame);
            image.ReadPixels(new Rect(0,0,size,size),0,0);
            image.Apply();
            File.WriteAllBytes("Logs/"+name+".png",image.EncodeToPNG());
            return image.GetPixels32();
        }
        finally{RenderTexture.active=old;ResidentModel.Free(image);}
    }

    // Brute-force reference deliberately ignores both body and limb bounds.
    static void CheckVolumes(BlockModelActor actor,TissueBody t)
    {
        var root=actor.transform;
        var random=new System.Random(1701);
        int checks=0;
        for(int pass=0;pass<4;pass++)
        {
            root.localScale=new Vector3(.21f,.17f,.26f);
            root.SetPositionAndRotation(new Vector3(3*pass,1,-7),Quaternion.Euler(4,pass*77,10));
            if(pass==2)
            {
                actor.Joint(5).localRotation=Quaternion.Euler(20,37,4);
                t.PoseChanged();
            }
            else t.RootMoved();
            actor.HideGeometry(pass%2==1);
            foreach(var pair in actor.Surfaces)
            {
                if(!t.parts.TryGetValue(pair.Key,out var g) || !g.Available)continue;
                var point=pair.Value.transform.TransformPoint(g.bounds.center);
                var dir=new Vector3((float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f,1).normalized;
                var ray=new Ray(point-dir*5,dir);
                float best=10,direct=10;
                int id=0;
                MeshFilter first=null;
                foreach(var test in actor.Surfaces)
                {
                    if(!t.parts.TryGetValue(test.Key,out var other) || !other.Available || !test.Value.gameObject.activeSelf)continue;
                    var inv=test.Value.transform.worldToLocalMatrix;
                    if(id==0 && other.Get(Vector3Int.FloorToInt(test.Value.transform.InverseTransformPoint(point)*16))!=0)id=other.id;
                    var local=inv.MultiplyVector(dir);
                    float scale=local.magnitude;
                    if(other.Raycast(new Ray(inv.MultiplyPoint3x4(ray.origin),local),direct*scale,out float distance,out _) &&
                        distance/scale<=direct){direct=distance/scale;first=test.Value;}
                }
                bool hit=t.Raycast(ray,ref best,out var struck);
                Check(hit==(first!=null) && first==struck && Mathf.Abs(direct-best)<.00001f && t.Part(point)==id,
                    "поворот, движение и скрытие части "+pair.Key);
                checks++;
            }
        }
        actor.HideGeometry(false);
        root.SetPositionAndRotation(Vector3.zero,Quaternion.identity);root.localScale=Vector3.one;
        t.PoseChanged();
        Debug.Log($"VOLUMES {checks} ray and point pairs PASS");
    }

    static void CheckPatch(BlockModelActor actor,GrowthBody anatomy)
    {
        bool human=!actor.model.rig.Animal;
        var t=actor.tissue=TissueBody.Create(actor.model,human,new BodyScars(),actor,anatomy);
        actor.gameSkin=true;
        CheckVolumes(actor,t);
        int part=human?14:AnimalModel.Body;
        var g=t.parts[part];
        var f=actor.Surfaces[part];
        var visual=new TissueBody.Visuals(System.Threading.Tasks.Task.Factory);
        for(int pass=0;pass<2;pass++)
        {
            int k=Array.FindIndex(g.pages,p=>p!=null && Array.Exists(p,b=>b>0));
            var cell=g.Origin(k)+TissueBody.Grid.Position(Array.FindIndex(g.pages[k],b=>b>0));
            Check(t.Excavate(g,cell,3)>0,"срез");
            t.Finish(default);
            if(pass==0)actor.RefreshWound(g);
            else
            {
                actor.HideGeometry(true);
                visual.Schedule(t);
                Check(visual.Count==0 && t.pendingVisual && g.Get(cell)==0 && !f.GetComponent<Renderer>().enabled,
                    "изменение ткани за пределами обзора");
                actor.HideGeometry(false);
                visual.Schedule(t);
                Check(visual.Count>0 && !t.pendingVisual && f.GetComponent<Renderer>().enabled,"возврат в обзор");
                visual.Draw(100);
                // A second impact during a pending mesh job must survive upload.
                if(visual.Count>0)
                {
                    int last=Array.FindLastIndex(g.pages,p=>p!=null && Array.Exists(p,b=>b>0));
                    var other=g.Origin(last)+TissueBody.Grid.Position(Array.FindLastIndex(g.pages[last],b=>b>0));
                    Check(t.Excavate(g,other,4)>0,"повторное попадание");
                    t.Finish(default);
                    visual.Schedule(t);
                }
                for(int i=0;i<3000 && visual.Count>0;i++)
                {
                    visual.Draw(2);
                    if(visual.Count>0)System.Threading.Thread.Sleep(1);
                }
                Check(visual.Count==0,"очередь ранения");
            }
            Check(g.dirty.Count==0 && g.Get(cell)==0,"потерян срез");
            var blocks=new List<BlockModel.Block>();
            for(int i=0;i<g.pages.Length;i++)ResidentSurface.EmitPage(g,i,blocks);
            // Сравниваем с полной сборкой того же среза, включая цвет рваной кромки.
            Check(ResidentSurface.TryBuild(actor.model,part,out var expected,out _,null,blocks,game:true,
                marks:t.scars),"полная сборка раны");
            try
            {
                var found=f.sharedMesh;
                Check(found.vertexCount==expected.vertexCount && found.GetIndexCount(0)==expected.GetIndexCount(0) &&
                    ResidentSurface.MatchingFaces(found,expected),"поверхность после ранения");
                if(pass==0)found.UploadMeshData(true);
            }
            finally{ResidentModel.Free(expected);}
        }
    }
}

internal sealed partial class ResidentSurface
{
    internal static bool MatchingFaces(Mesh a,Mesh b)
    {
        if(!sources.TryGetValue(a,out var left) || !sources.TryGetValue(b,out var right) ||
            left.Length!=right.Length)return false;
        // The patch and a full rebuild enumerate pages in different orders.
        static (short,short,short,short) Key(SkinFace f)=>(f.x,f.y,f.z,f.code);
        return left.OrderBy(Key).SequenceEqual(right.OrderBy(Key));
    }
}
#endif
