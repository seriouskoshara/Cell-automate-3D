using System;
using System.Collections.Generic;
using UnityEngine;
using K=GrowthKind;
using Node=GrowthBody.Node;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthRun
{
    // The same number can be a human hand, a front paw or absent on a bird.
    // Newly grown segments keep their own role irrespective of their number.
    static K HumanPart(int part)=>part switch
    {
        1 or 2=>K.Leg,3 or 4=>K.Arm,5=>K.Head,6 or 7=>K.Shin,8 or 9=>K.Foot,
        10 or 11=>K.Forearm,12 or 13=>K.Hand,14=>K.Torso,_=>K.Origin
    };

    internal static K Role(GrowthBody b,Node n)
    {
        // A rib cage, an abdomen and a larynx use the same drawing operators
        // as a torso or a neck. They cannot carry another skeleton.
        if(n.kind==K.Torso && n.program!="Trunk" || n.kind==K.Neck && n.program=="Throat")return K.Origin;
        if(n.kind!=K.Origin)return n.kind;
        if(b.human)return HumanPart(n.id);
        return n.id switch
        {
            AnimalModel.Body=>K.Torso,AnimalModel.Head=>K.Head,AnimalModel.Neck=>K.Neck,
            AnimalModel.Tail=>K.Tentacle,5 or 8=>K.Leg,6 or 9=>K.Shin,
            7 or 10 or 13 or 16=>K.Foot,
            11 or 14=>b.nodes.ContainsKey(13)?K.Leg:K.Wing,
            12 or 15=>b.nodes.ContainsKey(13)?K.Shin:K.Wing,_=>K.Origin
        };
    }

    static bool LimbPart(K k)=>k is K.Arm or K.Forearm or K.Hand or K.Leg or K.Shin or K.Foot;

    static bool Matches(GrowthBody b,GrowthRecipe r,Node n)
    {
        var role=Role(b,n);
        if(r.id=="CrossHand")return role==K.Torso;
        if(r.id=="Merge")return n.id==(b.human?14:AnimalModel.Body);
        if(n.kind==K.Torso && r.kind is K.Torso or K.Fork or K.Divide)return false;
        var usual=HumanPart(r.part);
        if(!b.human)usual=usual switch{K.Arm=>K.Leg,K.Forearm=>K.Shin,K.Hand=>K.Foot,_=>usual};
        return role==usual || r.kind==K.Head && role==K.Neck ||
            r.kind==K.Leg && b.human && n.id is 1 or 2;
    }

    static bool Anchor(GrowthBody b,Node n,Node lost,int h)
    {
        if(n.id==lost.parent || n.id==lost.id || !b.Usable(n.id))return false;
        return h<=GrowthRecipe.UnrestrictedH || n.kind is not (K.Organ or K.Eye);
    }

    static bool CanTarget(GrowthBody b,GrowthRecipe r,Node n,int h)
    {
        if(r.id=="Giant")return n.id==(b.human?14:AnimalModel.Body);
        if(r.kind==K.Regrow)
        {
            if(n.present || !b.lost.TryGetValue(n.id,out var saved) || saved.Count==0 || !b.Usable(n.parent))return false;
            if(r.id=="Graft")return b.human?n.id<14 && n.id!=5:n.id is >=5 and <=16;
            if(r.id is "Over" or "Wander" && !LimbPart(Role(b,n)))return false;
            if(r.id!="Wander")return true;
            foreach(var p in b.nodes.Values)if(Anchor(b,p,n,h))return true;
            return false;
        }
        if(r.kind==K.Repair)
            return n.present && n.volume>0 && (r.id!="Restore" || n.kind==K.Organ) &&
                (r.id!="BoneHeal" || LimbPart(Role(b,n)) || Role(b,n) is K.Torso or K.Head or K.Neck or K.Joint);
        if(!b.Usable(n.id) || !Fits(b,r,n))return false;
        if(r.id=="GroundSpur")return Role(b,n)==K.Foot;
        if(r.id=="WallHook")return Role(b,n)==(b.human?K.Forearm:K.Shin);
        if(h<=GrowthRecipe.UnrestrictedH)return true;
        return n.kind is not (K.Organ or K.Eye);
    }

    internal static bool HasTarget(GrowthBody b,GrowthRecipe r,int part=0,int h=100)
    {
        if(part>0)return b.nodes.TryGetValue(part,out var n) && CanTarget(b,r,n,h);
        foreach(var p in b.nodes.Values)if(CanTarget(b,r,p,h))return true;
        return false;
    }

    internal static string Rejection(GrowthBody b,GrowthRecipe r,int part,int h)
    {
        if(r.kind==K.Regrow)return "Нет утраты с подходящим креплением";
        if(r.kind==K.Repair || !b.nodes.TryGetValue(part,out var n))return "Нет подходящей ткани";
        if(!b.Usable(part))return "Повреждена часть или её основание";
        if(h>GrowthRecipe.UnrestrictedH && n.kind is K.Eye or K.Organ)
            return "Рост на органе доступен при H ≤ "+GrowthRecipe.UnrestrictedH;
        return "Не хватает исходной ткани или места в модели · "+r.title;
    }

    int Choose()
    {
        if(ev.part>0)return HasTarget(body,recipe,ev.part,ev.before)?ev.part:0;
        var preferred=new List<int>();
        var thighs=new List<int>();
        var candidates=new List<Node>();
        Node hurt=null;
        foreach(var n in body.nodes.Values)
        {
            if(!CanTarget(body,recipe,n,ev.before))continue;
            if(recipe.kind==K.Repair)
            {
                if(hurt==null || n.injury>hurt.injury)hurt=n;
                continue;
            }
            candidates.Add(n);
            if(recipe.kind==K.Regrow || Matches(body,recipe,n))
            {
                if(recipe.kind==K.Leg && Role(body,n)==K.Leg)thighs.Add(n.id);
                else preferred.Add(n.id);
            }
        }
        if(hurt!=null)return hurt.id;
        if(candidates.Count==0)return 0;
        // A missing branch has zero current volume. Its saved tissue is
        // the repair target even when all other anatomy preferences are off.
        if(recipe.kind==K.Regrow)return candidates[rng.Next(candidates.Count)].id;
        // A plausible anatomical parent is a bias, not a whitelist. At low H
        // every live branch competes, including small, previously grown organs.
        if(ev.before>GrowthRecipe.UnrestrictedH && ev.error!=GrowthError.Position &&
            (preferred.Count>0 || thighs.Count>0) && rng.Next(100)<80)
        {
            if(thighs.Count>0 && (preferred.Count==0 || rng.Next(100)<ev.thigh))
                return thighs[rng.Next(thighs.Count)];
            return preferred[rng.Next(preferred.Count)];
        }
        double total=0;
        int choice=0;
        foreach(var n in candidates)
        {
            double weight=Math.Sqrt(n.volume);
            if(ev.error==GrowthError.Position && Matches(body,recipe,n))weight*=.05;
            total+=weight;
            if(rng.NextDouble()*total<weight)choice=n.id;
        }
        return choice;
    }

    // Only for recorded version 4 signals without freeSite. Their original
    // coordinates matter to the reconstruction of subsequent wounds.
    void LocateArchived()
    {
        size=(ev.error==GrowthError.Giant?1.58f:ev.error==GrowthError.Dwarf?.56f:1)*(body.human?1:.48f);
        var k=recipe.kind;
        var role=Role(body,target);
        // Full limbs already use the distances between the host's joints.
        if(!LimbPart(k) && k is not (K.Regrow or K.Head or K.Torso or K.Fork or K.Joint))
            size=FitScale(role)*(ev.error==GrowthError.Giant?1.48f:ev.error==GrowthError.Dwarf?.65f:1);
        int side=target.side;
        if(side==0)
        {
            int occupied=0;
            foreach(var n in body.nodes.Values)
                if(n.parent==target.id && n.present && n.id>=32 && Slot(n.program)==Slot(id))occupied+=n.side;
            side=occupied!=0?-Math.Sign(occupied):rng.Next(2)==0?-1:1;
        }
        V lateral=V.right*side;
        if(k==K.Regrow)k=Role(body,body.nodes[ev.part]);
        outward=k switch
        {
            K.Hair or K.Head or K.Neck=>V.up,
            K.Sac or K.Wing or K.Spider or K.Tentacle or K.Fork=>V.back,
            K.Eye or K.Mouth or K.Teeth or K.Jaw or K.Tongue or K.Ear=>V.forward,
            K.Arm or K.Forearm=>lateral,
            K.Leg or K.Shin or K.Foot or K.Hand or K.Plant or K.Finger=>V.down,
            _=>target.side==0?V.forward:lateral
        };
        V site=outward*.82f;
        if(id is "Ribs" or "Skin" or "Fold" or "Fur" or "Chitin" or "Scales" or "Shell" or "Armadillo")
        {
            outward=LimbPart(role)?lateral:id is "Fur" or "Shell" or "Armadillo"?
                body.human?V.back:V.up:V.forward;
            site=outward*.95f;
        }
        if(id is "Spine" or "SplitSpine" or "Snake")
        {
            outward=role==K.Torso?(body.human?V.back:V.up):target.side!=0?lateral:V.forward;
            site=outward*.9f;
        }
        if(role==K.Torso)
        {
            switch(k)
            {
                case K.Torso when id=="Pelvis":
                    site=new V(0,-.7f,.98f);
                    break;
                case K.Torso when id=="Chest":
                    site=new V(0,.27f,.98f);
                    break;
                case K.Torso when id=="Trunk":
                    site=new V(side*.78f,.1f,-.78f);
                    outward=(V.back+lateral).normalized;
                    break;
                case K.Arm:
                    site=new V(side*.82f,.16f,-.7f);
                    outward=(lateral+V.back*.8f).normalized;
                    break;
                case K.Leg:
                    if(!body.human)
                    {
                        site=new V(side*.94f,-.1f,0);
                        outward=(V.down+lateral*.32f).normalized;
                        break;
                    }
                    // After choosing the torso, split between pelvis, lower back and abdomen.
                    int zone=rng.Next(115);
                    site=zone<100?new V(side*.67f,-.78f,-.77f):
                        new V(side*.55f,-.38f,zone<110?-1:1);
                    outward=(V.down+lateral*.32f+V.forward*(zone<110?-.38f:.45f)).normalized;
                    break;
                case K.Neck:case K.Head:
                    site=new V(side*.74f,.79f,-.2f);
                    outward=(V.up+lateral*.72f).normalized;
                    break;
                case K.Wing:
                    if(!body.human)outward=V.up;
                    site=new V(id=="Wing"?side*.53f:0,body.human?.4f:.94f,body.human?-.94f:.15f);
                    break;
                case K.Organ:
                    // Inside the rib cage / abdomen, with room for the tip.
                    site=id switch
                    {
                        "Heart" or "Brain"=>new V(.32f,.42f,-.25f),
                        "Lung"=>new V(side*.48f,.5f,-.22f),
                        "Liver" or "Stomach"=>new V(id=="Liver"?.48f:-.48f,-.12f,-.18f),
                        _=>new V(0,-.44f,-.35f)
                    };
                    break;
                case K.Mouth:
                    site=new V(0,-.37f,.98f);
                    break;
                case K.Sac when id!="Outside":
                    site=new V(side*.88f,-.12f,-.58f);
                    outward=(lateral+V.back*.5f).normalized;
                    break;
                case K.Tentacle when id is "Tentacle" or "Flexible":
                    site=new V(side*.82f,.02f,-.76f);
                    outward=(lateral+V.back).normalized;
                    break;
                case K.Tentacle when id is "Tail" or "GrabTail" or "Scorpion":
                    site=new V(0,body.human?-.7f:0,-1);
                    break;
            }
        }
        else if(k==K.Eye && role==K.Arm)
        {
            site=new V(side*.65f,.58f,.8f);
            outward=(V.forward+lateral*.55f).normalized;
        }
        else if(id=="Sting" && role==K.Tentacle)
        {
            site=outward=target.axis;
        }
        else if(k==K.Leg && role==K.Leg)
        {
            site=new V(side*.9f,.62f,-.44f);
            outward=(V.down+lateral*.38f+V.back*.23f).normalized;
        }
        else if(k is K.Hand or K.Foot or K.Shin or K.Forearm && LimbPart(role))
        {
            // Fork beside the existing wrist, ankle, knee or elbow.
            V axis=target.axis==V.zero?V.down:target.axis;
            V transverse=V.ProjectOnPlane(lateral,axis).normalized;
            site=axis*.9f+transverse*.94f;
            outward=(axis+transverse*.63f).normalized;
        }
        else if(k==K.Head && role==K.Neck)
        {
            site=target.axis==V.zero?V.up:target.axis;
            outward=V.up;
        }
        else if(role==K.Head)
        {
            if(id is "Horn" or "Antler"){site=new V(.45f*side,.78f,.3f);outward=V.up;}
            else if(id is "Ear" or "Ears"){site=lateral+V.up*.15f;outward=lateral;}
            else if(id=="Antenna"){site=new V(0,.64f,.65f);outward=(V.up+V.forward*.72f).normalized;}
            else if(k==K.Eye)site=new V(0,.35f,.97f);
            else if(k is K.Mouth or K.Teeth or K.Jaw or K.Tongue)site=new V(0,-.48f,.98f);
            else if(id=="Proboscis"){site=V.forward;outward=V.forward;}
            else if(id is "Voice" or "Throat" or "Sand"){site=new V(0,-.8f,.42f);outward=V.down;}
            else if(id is "Gill" or "Acid"){site=new V(side*.85f,-.42f,.35f);outward=lateral;}
        }
        else if(k==K.Finger && role==K.Hand)
        {
            if(target.axis!=V.zero)outward=target.axis;
            site=outward*.8f+lateral*.72f;
        }
        else if(id is "Nails" or "Claw" or "Talon" or "Callus" or "Membrane")
        {
            outward=target.axis!=V.zero?target.axis:role==K.Foot?V.forward:V.down;
            site=outward;
        }
        if(id is "Shoot" or "Flower" or "Mycelium" or "Fruit" or "Spore" or "Needles" or "Plume")
        {
            outward=body.human?(V.back+V.up*.38f).normalized:V.up;
            site=new V(0,body.human?.55f:1,body.human?-.96f:0);
        }
        if(id=="Abdomen"){outward=V.back;site=new V(0,body.human?-.62f:0,-1);}
        if(ev.error==GrowthError.Position && Matches(body,recipe,target))
        {
            // Move within the chosen anatomical zone and keep its normal.
            V tangent=V.Cross(outward,Math.Abs(outward.y)>.9f?V.forward:V.up).normalized;
            site+=tangent*(rng.Next(2)==0?-.2f:.2f);
        }
        if(ev.error==GrowthError.Invert)outward=-outward;
        if(ev.error==GrowthError.Rotate)outward=Quaternion.AngleAxis(72,V.forward+V.up)*outward;
        outward=ev.direction switch{1=>V.forward,2=>V.back,3=>V.up,4=>V.down,5=>V.left,6=>V.right,_=>outward};
        if(ev.direction!=0)site=outward*.9f;
        outward=Quaternion.AngleAxis(ev.angle,V.right)*outward;
        var b=target.bounds;
        origin=b.center*16+V.Scale(b.extents*16,site)+new V(ev.offsetX,ev.offsetY,0);
        if(k!=K.Organ)origin=Socket(origin,id is "Spike" or "Blade" or "Horn" or "Antler");
    }

    List<(V p,bool bone)> sockets;
    V Socket(V desired,bool bone=false)
    {
        // All tips in a plan share the same target and the same pre-growth surface.
        if(sockets==null)
        {
            sockets=new();
            foreach(var block in body.blocks)
                if(block.partId==target.id && (AllowEyeRoot || !body.EyeCell(block.partId,block.materialId)))
                    sockets.Add((block.Box.center*16,GrowthBody.IsBone(block.materialId)));
        }
        float best=float.MaxValue;
        V result=desired;
        bool foundBone=false;
        foreach(var (p,isBone) in sockets)
        {
            bool hard=bone && isBone;
            if(foundBone && !hard)continue;
            float distance=(p-desired).sqrMagnitude;
            if(distance>=best && foundBone==hard)continue;
            best=distance;foundBone=hard;result=p;
        }
        return result;
    }
}
