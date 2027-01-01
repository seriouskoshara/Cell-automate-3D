using System;
using UnityEngine;
using K=GrowthKind;
using V=UnityEngine.Vector3;
using Cell=UnityEngine.Vector3Int;

// Sample the volume of the selected host, then walk out of that tissue.
// The worker uses only the rest lattice. Neither skinning nor camera pose
// affect the result. A separate random stream keeps the shape reproducible.
internal sealed partial class GrowthRun
{
    bool AllowEyeRoot=>ev.before<=GrowthRecipe.UnrestrictedH && target.kind==K.Eye;

    void Locate()
    {
        // These programs choose their own sockets using the host's landmarks.
        if(id is "LashArms" or "MawTail" or "VaultLegs" or "BoneStilts" or
            "HeartShield" or "LungShutters" or "BrainCrown" or
            "SpitFan" or "PitchMaw" or "SmokeHood" or "WatchBloom" or "RamYoke" or "Choir")return;
        if(!ev.freeSite){LocateArchived();return;}
        var k=recipe.kind;
        var role=Role(body,target);
        size=(ev.error==GrowthError.Giant?1.58f:ev.error==GrowthError.Dwarf?.56f:1)*(body.human?1:.48f);
        if(!LimbPart(k) && k is not (K.Regrow or K.Head or K.Torso or K.Fork or K.Joint))
            size=FitScale(role)*(ev.error==GrowthError.Giant?1.48f:ev.error==GrowthError.Dwarf?.65f:1);
        if(k==K.Regrow)k=Role(body,body.nodes[ev.part]);

        V manual=ev.direction switch {1=>V.forward,2=>V.back,3=>V.up,4=>V.down,5=>V.left,6=>V.right,_=>V.zero};
        bool offset=ev.offsetX!=0 || ev.offsetY!=0;
        var random=new System.Random(GrowthCatalog.Seed(ev.seed,ev.actor,ev.cycle,18+ev.siteAttempt));
        if(offset && manual!=V.zero)
        {
            // An explicitly aimed range experiment, e.g. the four dorsal legs.
            origin=Socket(target.bounds.center*16+V.Scale(target.bounds.extents*14.4f,manual)
                +new V(ev.offsetX,ev.offsetY,0));
            outward=manual;
        }
        else
        {
            PickTissue(k,manual,random);
            if(offset)origin=Socket(origin+new V(ev.offsetX,ev.offsetY,0));
            if(manual!=V.zero)outward=manual;
        }
        if(ev.error==GrowthError.Invert)outward=-outward;
        if(ev.error==GrowthError.Rotate)outward=Quaternion.AngleAxis(72,V.forward+V.up)*outward;
        outward=Quaternion.AngleAxis(ev.angle,V.right)*outward;
    }

    void PickTissue(K k,V manual,System.Random random)
    {
        var box=target.bounds;
        var min=Cell.RoundToInt(box.min*16)-Cell.one;
        var dims=Cell.RoundToInt(box.size*16)+Cell.one*2;
        long cells=(long)dims.x*dims.y*dims.z;
        V Centre(Cell p)=>(V)(min+p)+V.one*.5f;
        V Jitter()=>new V((float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f);
        // Keep a sparse, very long branch from allocating its entire AABB.
        if(cells>4000000 || cells<=0)
        {
            outward=Jitter().normalized;
            origin=Socket(box.center*16+V.Scale(outward,box.size*16));
            return;
        }
        int slice=dims.x*dims.y;
        var map=System.Buffers.ArrayPool<byte>.Shared.Rent((int)cells);
        try
        {
            Array.Clear(map,0,(int)cells);
            foreach(var b in body.blocks)
            {
                var a=Cell.RoundToInt(b.min*16)-min;
                int w=16/b.divisions;
                if(a.x>=dims.x || a.y>=dims.y || a.z>=dims.z || a.x+w<=0 || a.y+w<=0 || a.z+w<=0)continue;
                bool host=b.partId==target.id && (AllowEyeRoot || !body.EyeCell(b.partId,b.materialId));
                byte mark=(byte)(host?2:1);
                for(int z=Math.Max(0,a.z);z<Math.Min(dims.z,a.z+w);z++)
                for(int y=Math.Max(0,a.y);y<Math.Min(dims.y,a.y+w);y++)
                {
                    int row=y*dims.x+z*slice;
                    for(int x=Math.Max(0,a.x);x<Math.Min(dims.x,a.x+w);x++)
                        if(mark>map[row+x])map[row+x]=mark;
                }
            }

            // Reservoir over actual tissue cells, independent of how identical
            // neighbouring cells were packed into 1/2, 1/4 or 1/8 blocks.
            const int probes=64;
            Span<int> samples=stackalloc int[probes];
            int count=0;
            for(int i=0;i<cells;i++)if(map[i]==2)
            {
                int slot=count<probes?count:random.Next(count+1);
                if(slot<probes)samples[slot]=i;
                count++;
            }
            bool wild=ev.before<=GrowthRecipe.UnrestrictedH || ev.error==GrowthError.Position;
            V preference=manual!=V.zero?manual:wild?V.zero:k switch
            {
                K.Wing or K.Spider or K.Tentacle or K.Sac=>body.human?V.back:V.up,
                K.Head or K.Neck or K.Hair=>V.up,
                K.Eye or K.Mouth or K.Teeth or K.Jaw or K.Tongue=>V.forward,
                K.Leg or K.Shin or K.Foot or K.Hand or K.Finger=>V.down,
                K.Arm or K.Forearm=>V.right*(target.side==0?(random.Next(2)==0?1:-1):target.side),
                _=>V.zero
            };
            bool inside=k==K.Organ;
            float total=0;
            origin=box.center*16;outward=V.up;
            for(int i=0;i<Math.Min(count,probes);i++)
            {
                int at=samples[i],axis=random.Next(3),sign=random.Next(2)==0?-1:1;
                int step=sign*(axis==0?1:axis==1?dims.x:slice);
                if(!inside)while(map[at+step]==2)at+=step;
                V p=Centre(new Cell(at%dims.x,at%slice/dims.x,at/slice));
                V normal=V.zero;normal[axis]=sign;
                float weight=inside || map[at+step]==0?1:.025f;
                if(preference!=V.zero)weight*=Mathf.Pow(2,2*V.Dot(normal,preference));
                // Avoid piling several roots onto the same few cells. Even a
                // crowded part remains eligible.
                foreach(var n in body.nodes.Values)
                    if(n.parent==target.id && n.present && n.id>=32 && (n.pivot*16-p).sqrMagnitude<64)
                    {weight*=.08f;break;}
                total+=weight;
                if(random.NextDouble()*total>=weight)continue;
                origin=p;
                outward=normal;
            }
            if(count==0)origin=Socket(origin);
            outward=(outward+preference*.62f+Jitter()*.44f).normalized;
        }
        finally{System.Buffers.ArrayPool<byte>.Shared.Return(map);}
    }
}
