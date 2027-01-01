using UnityEngine;
using Cell=UnityEngine.Vector3Int;
using Node=GrowthBody.Node;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthRun
{
    // The displaced heart and brain lose their native ID. Follow the surviving
    // organ on its own joint instead of guarding its old anatomical position.
    static Node Vital(GrowthBody b,int organ)
    {
        if(b.Usable(organ))return b.nodes[organ];
        foreach(var n in b.nodes.Values)
        {
            if(n.id<32 || !b.Usable(n.id))continue;
            if(organ==20 && n.program is "Heart" or "Move" or "Extrude" ||
               organ==17 && n.program is "Brain" or "ShiftBrain")return n;
        }
        return null;
    }

    static bool FitsOrganArmor(GrowthBody b,string program,Node host)
    {
        if(program=="LungShutters")
        {
            bool left=b.Usable(18) && b.nodes[18].parent==host.id;
            bool right=b.Usable(19) && b.nodes[19].parent==host.id;
            return (left || right) && b.next+(left && right?2:1)<=512;
        }
        return b.next+(program=="BrainCrown"?2:1)<=512 && Vital(b,program=="HeartShield"?20:17)?.parent==host.id;
    }

    void OrganArmor()
    {
        // All coordinates in this field are in sixteenths. Cast from the
        // organ's projection onto the real surface. Fill only air: keep every
        // existing organ, wound, tentacle and eye in its original voxel.
        var area=new Bounds(target.bounds.center*16,target.bounds.size*16);
        area.Expand(32);
        using var field=new TissueField(body,area);
        if(id=="LungShutters")
        {
            for(int i=18;i<=19;i++)
                if(body.Usable(i) && body.nodes[i].parent==target.id)
                    Shield(body.nodes[i],body.human?2:0,body.human || i==18?-1:1);
        }
        else if(id=="BrainCrown")
        {
            var brain=Vital(body,17);
            Shield(brain,1,1);
            Shield(brain,2,1);
        }
        else Shield(Vital(body,20),2,1);
        field.Commit(target.id,false);
        field.Bake();
        body.log.Add($"{recipe.title} · +{field.Count} клеток");

        void Shield(Node organ,int normal,int sign)
        {
            bool lung=id=="LungShutters",crown=id=="BrainCrown";
            bool brow=crown && normal==2;
            int across=normal==0?2:0,along=normal==1?2:1;
            var center=organ.bounds.center*16;
            var span=organ.bounds.extents*16;
            float scale=ev.error==GrowthError.Dwarf?.75f:ev.error==GrowthError.Giant?1.2f:1;
            int width=Mathf.Clamp(Mathf.CeilToInt((span[across]+(lung?1:3))*scale),3,18);
            int height=Mathf.Clamp(Mathf.CeilToInt((span[along]+2)*scale),3,21);
            int limit=Mathf.RoundToInt((sign>0?target.bounds.max:target.bounds.min)[normal]*16);
            int depth=body.human?5:3;
            var plate=New(target.id,center,brow?"Налобная пластина":lung?organ.title+" · щитки":recipe.title,GrowthKind.Armor);
            plate.armor=lung?.48f:crown?.62f:.72f;
            plate.coating=GrowthBody.Bone;
            float nearest=float.MaxValue;
            var origin=Cell.FloorToInt(center);
            for(int j=-height;j<=height;j++)
            for(int i=-width;i<=width;i++)
            {
                var cell=origin;
                cell[across]+=i;
                cell[along]+=j;
                float u=(cell[across]+.5f-center[across])/width;
                float v=(cell[along]+.5f-center[along])/height;
                float r=u*u+v*v;
                if(r>1)continue;
                cell[normal]=limit-(sign>0?1:0);
                while((cell[normal]-origin[normal])*sign>=0 && field.Read(cell).part!=target.id)
                    cell[normal]-=sign;
                if((cell[normal]-origin[normal])*sign<0)continue;
                if(brow && body.EyeCell(target.id,field.Read(cell).mat))continue;
                // A central keel, staggered gill slats, or three raised
                // crests. The thinner seams can be shot through independently.
                int ridge=lung?(j+height+Mathf.Abs(i)/3)%5:
                    crown?Mathf.RoundToInt(Mathf.Abs(u)*9)%6:Mathf.Abs(i);
                int layers=Mathf.CeilToInt(depth*(1-.5f*r))+(ridge<2?crown && !brow?5:2:0);
                if(lung && ridge==4)layers=1;
                int start=Mathf.RoundToInt(Mathf.Sqrt(r)*height);
                int end=start+layers;
                body.tick=Mathf.Max(body.tick,Mathf.Min(until,end));
                for(int d=1;d<=layers && start+d<=until;d++)
                {
                    cell[normal]+=sign;
                    if(field.Read(cell).mat!=0)break;
                    if(r<nearest)
                    {
                        nearest=r;
                        plate.pivot=((V)cell+V.one*.5f)/16;
                    }
                    int material=d<layers?GrowthBody.Bone:ridge<2?GrowthBody.Enamel:
                        lung?GrowthBody.Chitin:r>.78f?GrowthBody.Horn:GrowthBody.Bone;
                    field.Bid(cell,plate.id,material,3,plate.id);
                }
            }
            body.roots.Add(plate.pivot);
        }
    }
}
