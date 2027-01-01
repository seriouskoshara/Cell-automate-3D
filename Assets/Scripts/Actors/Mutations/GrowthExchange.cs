using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthRun
{
    internal static GrowthBody Branch(GrowthBody source,int root)
    {
        var b=source.Copy();
        b.lost.Clear();
        var remove=new List<int>();
        foreach(var n in b.nodes.Values)
            if(!n.present || root!=0 && !source.Linked(n.id,root))remove.Add(n.id);
        foreach(int id in remove)b.nodes.Remove(id);
        b.blocks.RemoveAll(block=>!b.nodes.ContainsKey(block.partId));
        foreach(var n in b.nodes.Values)if(!b.nodes.ContainsKey(n.parent))n.parent=0;
        b.Measure();
        return b;
    }

    internal static void Offer(GrowthEvent e,GrowthBody donor,int actor,int root)
    {
        if(root!=0 && !donor.Usable(root))return;
        var branch=Branch(donor,root);
        if(branch.blocks.Count==0)return;
        e.donor=actor;e.donorRoot=root;
        e.tissue=Convert.ToBase64String(GrowthSnapshot.Pack(branch,false));
    }

    void Exchange()
    {
        if(string.IsNullOrEmpty(ev.tissue)){body.status="Нет донора";return;}
        bool merge=id=="Merge";
        var graft=GrowthSnapshot.Unpack(Convert.FromBase64String(ev.tissue),body.materials);
        int trunk=graft.human?14:AnimalModel.Body;
        if(body.human!=graft.human || body.next+graft.nodes.Count>512 || merge && !graft.Usable(trunk) ||
            !merge && (target.present || target.id!=ev.donorRoot || !graft.nodes.ContainsKey(ev.donorRoot)))
        {body.status="Несовместимые части";return;}

        int parent=merge?target.id:target.parent;
        if(!merge && ev.anchor>0)
        {
            if(!body.nodes.TryGetValue(ev.anchor,out var site) || !Anchor(body,site,target,ev.before))
            {body.status="Нет крепления для переноса";return;}
            parent=site.id;
        }
        if(!body.Usable(parent)){body.status="Нет основания для приживления";return;}
        var host=body.nodes[parent];
        V a=merge?host.bounds.center:target.pivot;
        V offset;
        if(merge || ev.anchor>0)
        {
            // Place outside the occupied extent and knit a continuous bridge
            // between the nearest two real surface cells, including clothing.
            int side=ev.direction==5?-1:1;
            float outer=float.NegativeInfinity,inner=float.PositiveInfinity;
            foreach(var b in body.blocks)outer=Mathf.Max(outer,b.Box.center.x*side+b.Size*.5f);
            foreach(var b in graft.blocks)inner=Mathf.Min(inner,b.Box.center.x*side-b.Size*.5f);
            var donorBase=merge?graft.nodes[trunk]:graft.nodes[ev.donorRoot];
            offset=new V(side*(outer-inner+.125f),host.bounds.center.y-donorBase.bounds.center.y,
                host.bounds.center.z-donorBase.bounds.center.z);
            a=host.bounds.center+V.right*side*host.bounds.extents.x;
        }
        else offset=target.pivot-graft.nodes[ev.donorRoot].pivot;
        offset=(V)Vector3Int.RoundToInt(offset*16)/16;
        float best=float.MaxValue;
        foreach(var b in body.blocks)if(b.partId==parent)
        {
            V p=b.Box.center;
            float score=(p-(merge || ev.anchor>0?host.bounds.ClosestPoint(host.bounds.center+
                V.right*Mathf.Sign(offset.x)*100):target.pivot)).sqrMagnitude;
            if(score<best){best=score;a=p;}
        }
        int socket=merge?trunk:ev.donorRoot;
        V join=a;
        best=float.MaxValue;
        foreach(var b in graft.blocks)if(b.partId==socket)
        {
            var p=b.Box.center+offset;float score=(p-a).sqrMagnitude;
            if(score<best){best=score;join=p;}
        }
        if(best==float.MaxValue){body.status="Разрыв соединения";return;}
        var map=new Dictionary<int,int>();
        foreach(var n in graft.nodes.Values)
        {
            bool reuse=!merge && ev.anchor==0 && body.nodes.TryGetValue(n.id,out var lost) &&
                !lost.present && body.Linked(n.id,target.id) && n.id<32;
            map[n.id]=reuse?n.id:body.next++;
            if(reuse)body.lost.Remove(n.id);
        }
        int bridge=Mathf.Clamp(Mathf.CeilToInt((join-a).magnitude*16),1,TissueField.MaxTicks-32);
        int duration=Mathf.Min(TissueField.MaxTicks,bridge+32);
        body.tick=Math.Min(duration,until);
        foreach(var n in graft.nodes.Values)
        {
            var copy=n.Copy();copy.id=map[n.id];copy.pivot+=offset;
            copy.coating=body.HostTissue(copy.coating);
            if(copy.kind==GrowthKind.Origin && copy.id!=n.id)copy.kind=Role(graft,n);
            if(merge && n.id==trunk)copy.program="Merge";
            copy.parent=n.parent==0?parent:map[n.parent];
            copy.borrowed=true;copy.control*=ev.control>=0?ev.control*.01f:.15f;
            copy.mature&=body.tick==duration;
            body.nodes[copy.id]=copy;
        }
        int joint=map[socket];
        if(body.human && map.TryGetValue(13,out var hand) && hand==13)body.grip=graft.grip+offset;
        var destination=body.EditBlocks();
        int before=destination.Count;
        if(body.tick>=duration && destination.Capacity<before+graft.blocks.Count)
            destination.Capacity=before+graft.blocks.Count;
        float radius=0;
        foreach(var b in graft.blocks)radius=Mathf.Max(radius,(b.Box.center+offset-join).magnitude);
        foreach(var b in graft.blocks)
        {
            var p=b;p.partId=map[b.partId];p.min+=offset;
            if(body.tick<duration && (p.Box.center-join).magnitude>radius*(body.tick-bridge)/(duration-bridge))continue;
            p.materialId=body.HostTissue(p.materialId);
            destination.Add(p);
        }
        int transferred=body.blocks.Count;
        // The donor keeps its articulation, injuries, reserves and proportions.
        var region=new Bounds(a*16,V.zero);region.Encapsulate(join*16);region.Expand(8);
        using var field=new TissueField(body,region);
        int end=Math.Min(body.tick,bridge);
        for(int i=0;i<=end;i++)
        {
            var c=Vector3Int.FloorToInt(V.Lerp(a,join,i/(float)bridge)*16);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
            {
                var cell=c+new Vector3Int(x,y,z);
                if(field.Read(cell).mat==0)field.Bid(cell,joint,80,2,1);
            }
        }
        field.Commit(parent,false);field.Bake();
        body.added+=transferred-before;
        body.Measure();
        body.status=recipe.title+" • донор #"+ev.donor+" • "+graft.nodes.Count+" частей";
    }
}
