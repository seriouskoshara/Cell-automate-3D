using UnityEngine;
using V=UnityEngine.Vector3;
using M=GrowthBody;
using K=GrowthKind;

internal sealed partial class GrowthRun
{
    // Three independently vulnerable stalks, a single load-bearing yoke,
    // or two flared rib horns. Coordinates are in the tissue lattice.
    void Sentinel()
    {
        size=FitScale(id=="WatchBloom"?K.Head:K.Torso)*(ev.error==GrowthError.Dwarf?.7f:1);
        V Seat(float x,float y,float z)=>Socket(16*(target.bounds.center+
            V.Scale(target.bounds.extents,new V(x,y,z)))+new V(ev.offsetX,ev.offsetY,0));
        if(id=="WatchBloom")
        {
            for(int side=-1;side<=1;side++)
            {
                var at=Seat(.76f*side,.86f,-.5f);
                var stalk=New(target.id,at,recipe.title,K.Eye);
                stalk.eye=true;
                var tip=at+new V(16*side,side==0?25:16,-9)*size;
                var gaze=new V(side*1.5f,.06f,side==0?-1:.45f).normalized;
                int t=Tube(stalk.id,at,tip,4*size,2.4f*size,M.Raw,M.Tendon,
                    bend:new V(-3*side,3,-2)*size);
                int first=tips.Count;
                Eye(stalk,tip,gaze,5*size);
                for(int i=first;i<tips.Count;i++)tips[i].start+=t;
            }
            return;
        }
        if(id=="RamYoke")
        {
            var at=Seat(0,.27f,1);
            var yoke=New(target.id,at,recipe.title,K.Spike);
            yoke.force=1.48f;
            var nose=at+V.forward*(26*size);
            int t=Tube(yoke.id,at,nose,10*size,8*size,M.Raw,M.Bone);
            Tube(yoke.id,nose,nose+V.forward*8*size,11*size,7*size,M.Chitin,M.Bone,t);
            for(int side=-1;side<=1;side+=2)
            {
                var root=Seat(side*.74f,.52f,.87f);
                var elbow=root+new V(side*14,4,19)*size;
                int join=Tube(yoke.id,root,elbow,7*size,5*size,M.Bone,M.Tendon);
                Tube(yoke.id,elbow,nose,5*size,6*size,M.Horn,M.Bone,join);
                Tube(yoke.id,elbow,elbow+new V(-side*4,11,15)*size,5*size,.9f*size,M.Horn,M.Bone,join);
            }
            return;
        }
        for(int side=-1;side<=1;side+=2)
        {
            var at=Seat(side*.8f,.42f,-.92f);
            var horn=New(target.id,at,recipe.title,K.Neck);
            var bend=at+new V(side*12,18,-18)*size;
            var end=bend+new V(side*7,23,7)*size;
            var axis=new V(side*.54f,.64f,1).normalized;
            int t=Tube(horn.id,at,bend,6*size,4*size,M.Raw,M.Clot);
            t=Tube(horn.id,bend,end,4*size,5*size,M.Muscle,M.Tendon,t,bend:V.back*6*size);
            var bell=end+axis*16*size;
            t=Tube(horn.id,end,bell,5*size,10*size,M.Raw,M.Clot,t,hollow:true);
            // Teeth curve over a dark throat, leaving the centre exposed.
            Tube(horn.id,bell,bell+axis*2*size,8*size,7*size,M.Chitin,0,t);
            V radial=V.Cross(axis,V.up).normalized;
            for(int j=0;j<10;j++)
            {
                var ray=Quaternion.AngleAxis(j*36,axis)*radial;
                var tooth=bell+ray*9*size;
                Tube(horn.id,tooth,tooth+(axis*5-ray*3)*size,2*size,.65f*size,M.Enamel,0,t+1);
            }
        }
    }
}
