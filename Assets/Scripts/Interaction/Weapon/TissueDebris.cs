using System.Collections.Generic;
using UnityEngine;

public partial class Projectiles
{
    // Одна траектория на ветвь от места разрыва. Отдельно запоминаем
    // фрагменты внутри сустава, например срез предплечья вместе с кистью.
    readonly List<(int group,int part,bool whole)> detached=new();
    readonly List<int> roots=new();

    bool CopySkin(MeshFilter surface,TissueBody.Grid grid,BlockModelActor actor,Matrix4x4 basis,ref int count)
    {
        if(count==MaxPieces || !surface.sharedMesh)return false;
        // Кэш модели может быть общим, а тело может смениться при росте.
        // Копия живёт до освобождения слота, не зависит от костей владельца.
        var skin=grid!=null && grid.dirty.Count>0?
            ResidentSurface.Patch(actor.model,grid,surface.sharedMesh,actor.substances):
            Object.Instantiate(surface.sharedMesh);
        if(!skin)return false;
        scratchPieces[count++]=new Piece{transform=basis,skin=skin};
        return true;
    }

    internal void ThrowTissue(TissueBody body,ActorHit hit,float vs,HashSet<int> autonomous=null,
        Vector3 velocity=default)
    {
        if(body.lostParts.Count==0 && body.fragments.Count==0)return;
        var actor=body.actor;
        bool shown=!actor.GeometryHidden || rangeCamera;
        if(shown)Palette(actor);
        detached.Clear();roots.Clear();
        bool Whole(int id)=>body.parts.TryGetValue(id,out var g) && g.count>0 &&
            body.lostParts.Contains(id) && autonomous?.Contains(id)!=true;
        bool Severed(int id)=>id>0 && id!=body.root && !(body.human && id is >=14 and <32);
        int cuts=0;
        foreach(int id in body.lostParts)
        {
            if(!Whole(id))continue;
            int root=id;
            while(root!=body.root && Whole(body.parts[root].parent))root=body.parts[root].parent;
            if(!roots.Contains(root))
            {
                roots.Add(root);
                if(Severed(root))cuts++;
            }
            detached.Add((root,id,true));
        }
        foreach(var pair in body.fragments)
        {
            if(pair.Value.Count==0)continue;
            int group=-pair.Key;
            // После поперечного среза сокет дочерней части ещё может
            // находиться в отделённой ткани её родителя.
            foreach(int root in roots)
            {
                if(root<=0 || body.parts[root].parent!=pair.Key)continue;
                var pivot=body.parts[root].pivot/16;
                foreach(var block in pair.Value)
                    if(block.Box.SqrDistance(pivot)<.25f){group=root;break;}
                if(group>0)break;
            }
            if(group<0)roots.Add(group);
            detached.Add((group,pair.Key,false));
        }

        // Не даём взрыву развернуть весь организм в набор новых мешей.
        int skins=6,patchBudget=8192;
        foreach(int root in roots)
        {
            // Мелкая крошка не должна вытеснять целые конечности и их капли.
            bool scrap=root<0 && body.fragments[-root].Count<48;
            if(scrap && limbCount==limbs.Length)continue;
            int count=0;
            Bounds bounds=default;
            bool found=false;
            var joint=actor.Joint(Mathf.Abs(root)).position/vs;
            var cut=joint;
            foreach(var entry in detached)
            {
                if(entry.group!=root || !actor.Surfaces.TryGetValue(entry.part,out var surface) || !surface)continue;
                var g=body.parts[entry.part];
                var basis=Matrix4x4.Scale(Vector3.one/vs)*surface.transform.localToWorldMatrix;
                if(entry.whole)
                {
                    Include(TissueBody.Enclose(basis,g.bounds));
                    if(!shown)continue;
                    int cost=g.dirty.Count>0?g.count:0;
                    if(skins>0 && cost<=patchBudget && CopySkin(surface,g,actor,basis,ref count))
                    {
                        skins--;patchBudget-=cost;
                    }
                    else PartBoxes(g,basis,ref count);
                    continue;
                }

                var blocks=body.fragments[g.id];
                var box=blocks[0].Box;
                var near=g.pivot/16;
                float closest=float.PositiveInfinity;
                foreach(var b in blocks)
                {
                    box.Encapsulate(b.Box);
                    float d=(b.Centroid-near).sqrMagnitude;
                    if(d<closest){closest=d;cut=basis.MultiplyPoint3x4(b.Centroid);}
                }
                Include(TissueBody.Enclose(basis,box));
                if(!shown || count>=MaxPieces)continue;
                if(skins>0 && blocks.Count>=48 && blocks.Count<=patchBudget &&
                    ResidentSurface.TryBuild(actor.model,g.id,out var mesh,out _,actor.substances,blocks,game:true) && mesh)
                {
                    scratchPieces[count++]=new Piece{transform=basis,skin=mesh};
                    skins--;patchBudget-=blocks.Count;
                }
                else
                {
                    int samples=Mathf.Min(blocks.Count,MaxChips);
                    for(int i=0;i<samples;i++)
                    {
                        var b=blocks[i*blocks.Count/samples];
                        PieceBox(ref count,basis,b.Box,b.materialId);
                    }
                }
            }
            if(!found)continue;
            var center=bounds.center;
            var axis=hit.WoundAxis.normalized;
            if(hit.type==DamageType.Blast && hit.point!=default)axis=(center-hit.point/vs).normalized;
            // Ось вращения проходит через саму часть. Срез и источник
            // капель сохраняют собственное смещение от центра.
            cut=bounds.ClosestPoint(cut);
            float volume=Severed(root)?SeverBlood(actor,body.Stump(root),cut*vs,vs,axis,1f/cuts):0;
            var shift=Matrix4x4.Translate(-center);
            for(int j=0;j<count;j++)scratchPieces[j].transform=shift*scratchPieces[j].transform;
            float power=Mathf.Clamp((.86f+.12f*hit.impulse.magnitude)/(1+.095f*bounds.extents.magnitude),.52f,1.46f);
            bounds.center=Vector3.zero;
            LaunchLimb(count,bounds,center,cut,axis,hit.FromShot,volume,power,Vector3.ClampMagnitude(velocity/vs,10),scrap);

            void Include(Bounds box)
            {
                if(found)bounds.Encapsulate(box);else bounds=box;
                found=true;
            }
        }
    }
}
