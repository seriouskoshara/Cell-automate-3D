using System;
using System.Collections.Generic;
using UnityEngine;
using K=GrowthKind;
using V=UnityEngine.Vector3;
using Node=GrowthBody.Node;
using Block=BlockModel.Block;
using M=GrowthBody;
using S=HumanSection.Segment;

internal sealed partial class GrowthRun
{
    void Extend()
    {
        int length=ev.length>0?ev.length:8;
        if(ev.error==GrowthError.Giant)length*=2;
        if(ev.error==GrowthError.Dwarf || ev.error==GrowthError.EarlyStop)length=Math.Max(1,length/2);
        int delta=Math.Min(Math.Min(length,until),TissueField.MaxTicks);
        int sign=id=="Spine"?1:-1;
        float plane=Mathf.Round(target.bounds.center.y*16)/16;
        var moved=new HashSet<int>();
        // Decide once at the socket on the stretched segment. The rest of
        // the branch can hang below that plane (both arms, tails, fingers).
        var section=new HashSet<int>{target.id};
        foreach(var n in body.nodes.Values)
        {
            if(n==target || !body.Linked(n.id,target.id))continue;
            var socket=n;
            while(socket.parent!=target.id)socket=body.nodes[socket.parent];
            if(socket==n && n.present && n.kind==K.Organ &&
                n.bounds.min.y<plane && n.bounds.max.y>plane)section.Add(n.id);
            if((socket.pivot.y-plane)*sign<0)continue;
            moved.Add(n.id);
        }
        int area=0;
        foreach(var b in body.blocks)
        {
            if(!section.Contains(b.partId))continue;
            float y=sign>0?plane:plane-1/16f;
            if(y>=b.min.y && y<b.min.y+b.Size)area+=(16/b.divisions)*(16/b.divisions);
        }
        if(area>0 && area*delta>TissueField.Limit)
        {
            delta=TissueField.Limit/area;stopped=true;
        }
        V offset=V.up*(sign*delta/16f);
        moveScars?.Invoke(moved,section,Mathf.RoundToInt(plane*16),sign*delta);
        foreach(int key in moved)
        {
            body.nodes[key].pivot+=offset;
            if(!body.lost.TryGetValue(key,out var saved))continue;
            // Keep the template for a future regrowth in the same frame.
            var translated=new List<Block>(saved.Count);
            foreach(var old in saved){var block=old;block.min+=offset;translated.Add(block);}
            body.lost[key]=translated;
        }
        if(moved.Contains(13) || target.id==13)body.grip+=offset;
        var result=new List<Block>(body.blocks.Count);
        foreach(var b in body.blocks)Slice(b);
        body.ReplaceBlocks(result);
        body.tick=delta;
        body.Measure();
        body.status=(stopped?"Предел роста • ":"")+target.title+" +"+delta+"/16";
        void Slice(Block b)
        {
            if(!section.Contains(b.partId))
            {
                if(moved.Contains(b.partId))b.min+=offset;
                result.Add(b);return;
            }
            float a=b.min.y, z=a+b.Size;
            if(a<plane && z>plane && b.divisions<16)
            {
                b.divisions*=2;
                for(int i=0;i<8;i++)
                {
                    var small=b;
                    small.min+=new V(i&1,i>>1&1,i>>2&1)*small.Size;
                    Slice(small);
                }
                return;
            }
            if(sign<0?z==plane:a==plane)
            {
                int w=16/b.divisions;
                for(int i=0;i<delta;i++)for(int x=0;x<w;x++)for(int k=0;k<w;k++)
                {
                    var layer=b;
                    layer.divisions=16;
                    layer.min=new V(b.min.x+x/16f,plane+(sign<0?-1-i:i)/16f,b.min.z+k/16f);
                    // Torn cloth stops at the wound. At the exposed edge,
                    // pairs of curved muscle bands meet at the sternum.
                    if(body.human && ResidentModel.Garment(b.materialId))
                    {
                        int u=Mathf.RoundToInt((layer.min.x-target.bounds.center.x)*16);
                        int v=Mathf.RoundToInt((layer.min.z-target.bounds.center.z)*16);
                        int side=Math.Abs(u);
                        int band=(i+Mathf.RoundToInt(side*.45f+2*Mathf.Sin(v*.32f))+80)%8;
                        int seam=1+Math.Abs((u*13+v*7)%4);
                        if(i>=seam && i<delta-seam)
                        {
                            layer.clothPin=false;
                            layer.materialId=side<2?GrowthBody.Tendon:band switch{
                                0=>GrowthBody.Clot,1 or 2=>GrowthBody.Muscle,3 or 4=>GrowthBody.Raw,
                                5 when side>8=>GrowthBody.Tendon,6=>GrowthBody.Blood,_=>GrowthBody.Muscle};
                        }
                    }
                    result.Add(layer);body.added++;
                }
            }
            if((b.Box.center.y-plane)*sign>0)b.min+=offset;
            result.Add(b);
        }
    }

    void Regenerate()
    {
        var role=Role(body,target);
        if(id=="Wander" || ev.error==GrowthError.Position && LimbPart(role))
        {
            var choices=new List<Node>();
            foreach(var p in body.nodes.Values)
                if(Anchor(body,p,target,ev.before) && (ev.anchor==0 || p.id==ev.anchor))choices.Add(p);
            if(choices.Count>0)
            {
                var lost=target;
                target=choices[rng.Next(choices.Count)];
                ev.anchor=target.id;
                Locate();
                Limb(role is K.Arm or K.Forearm or K.Hand,role is K.Hand or K.Foot?1:role is K.Forearm or K.Shin?2:3,outward);
                body.status=lost.title+" → "+target.title;
                return;
            }
            if(id=="Wander" || ev.anchor!=0){body.status="Нет крепления для переноса";return;}
        }

        // Every independent loss starts at its own socket. Finish the parent
        // before restoring its children, even if a folded limb is closer in space.
        var roots=new List<Node>{target};
        if(id=="Multi")
            foreach(var p in body.nodes.Values)
                if(p!=target && CanTarget(body,recipe,p,ev.before))roots.Add(p);
        int limit=Math.Min(TissueField.MaxTicks,until);
        // A complete restoration already knows the template sizes. Reserve
        // them in the private copy, avoiding a second copy of the whole body.
        if(limit==TissueField.MaxTicks)
        {
            int reserve=0;
            foreach(var pair in body.lost)
                if(id=="Multi" || body.Linked(pair.Key,target.id))reserve+=pair.Value.Count;
            body.EditBlocks(reserve);
        }
        foreach(var root in roots)RestoreBranch(root,0);
        body.status=body.tick==TissueField.MaxTicks?"Предел восстановления":
            body.lost.ContainsKey(target.id)?"Восстановление · "+target.title:"Восстановлено · "+target.title;
        if(id=="Over" && body.tick<limit && target.mature)
        {
            target=body.nodes[target.parent];
            body.Measure();Locate();
            Limb(role is K.Hand or K.Forearm or K.Arm,role is K.Hand or K.Foot?1:role is K.Forearm or K.Shin?2:3,outward,body.tick);
        }

        void RestoreBranch(Node n,int start)
        {
            if(start>=limit || !body.lost.TryGetValue(n.id,out var saved) || saved.Count==0)return;
            int finish=start+1;
            bool rejoin=id=="Rejoin";
            bool foreign=n.program!=null && GrowthCatalog.byId.TryGetValue(n.program,out var original) && original.foreign;
            var restoredBlocks=body.EditBlocks();
            foreach(var b in saved)
            {
                int t=rejoin?1:start+Mathf.CeilToInt((b.Box.center-n.pivot).magnitude*16);
                finish=Math.Max(finish,t);
                if(t>limit)continue;
                var restored=b;
                if(!rejoin && body.human && ResidentModel.Garment(b.materialId))restored.materialId=1;
                else if(!rejoin)restored.materialId=body.HostTissue(b.materialId,foreign);
                restoredBlocks.Add(restored);body.added++;
                n.present=true;
            }
            n.mature=finish<=limit;
            n.injury=0;
            if(!rejoin)n.control=ev.control>=0?Mathf.Clamp01(ev.control*.01f):.15f;
            body.tick=Math.Max(body.tick,Math.Min(finish,limit));
            if(!n.mature)return;
            body.lost.Remove(n.id);
            foreach(var child in body.nodes.Values)
                if(child.parent==n.id)RestoreBranch(child,rejoin?0:finish);
        }
    }

    void Limb(bool arm,int levels,V direction,int t=0)
    {
        int parent=target.id;
        var a=origin;
        bool natural=ev.direction==0 && ev.angle==0 && ev.error is not (GrowthError.Position or GrowthError.Rotate or GrowthError.Invert);
        V down=natural && Math.Abs(direction.y)<.2f?(direction+V.down*1.15f).normalized:direction;
        float lengthScale=ev.length>0?Mathf.Clamp(ev.length/32f,.35f,2.4f):1;
        if(ev.error==GrowthError.Overrun)lengthScale*=1.35f;
        float upperLength=arm?28:id=="Jump"?49:37,lowerLength=arm?27:36;
        float girth=size;
        Node paw=null;
        int coat=M.Skin,shin=M.Skin;
        if(!body.human && !arm && !recipe.foreign)
        {
            // Front and rear legs can be very different, particularly on a rabbit.
            int baseId=target.id is >=5 and <=16 && Role(body,target) is K.Leg or K.Shin or K.Foot
                ?5+(target.id-5)/3*3:a.x>0?8:5;
            if(body.nodes.TryGetValue(baseId,out var hip) && body.nodes.TryGetValue(baseId+1,out var knee) &&
                body.nodes.TryGetValue(baseId+2,out var ankle))
            {
                upperLength=V.Distance(hip.pivot,knee.pivot)*16/.48f;
                lowerLength=V.Distance(knee.pivot,ankle.pivot)*16/.48f;
                if(knee.Works)girth*=Mathf.Clamp(knee.bounds.size.x*16/6f,.46f,1.35f);
                coat=shin=1;
                foreach(var block in body.blocks)
                    if(block.partId==knee.id && block.materialId is >0 and <17){shin=block.materialId;break;}
                if(ankle.Works)paw=ankle;
                else if(body.nodes.TryGetValue(ankle.id+(baseId is 5 or 11?3:-3),out var other) && other.Works)paw=other;
                if(natural && ev.length==0 && size==.48f &&
                    (levels==3 && target.id==AnimalModel.Body || levels==2 && target==hip))
                {
                    float height=a.y-ankle.pivot.y*16;
                    float reach=(levels==3?upperLength+lowerLength:lowerLength)*size;
                    lengthScale=Mathf.Clamp(height/(Mathf.Max(.5f,-down.y)*reach),.55f,1.4f);
                }
            }
        }
        if(body.human && id is not ("Mantis" or "Jump" or "BirdLeg"))
        {
            int upperId=(arm?3:1)+(a.x>0?1:0),lowerId=upperId+(arm?7:5);
            if(body.nodes.TryGetValue(upperId,out var first) && body.nodes.TryGetValue(lowerId,out var middle) &&
                body.nodes.TryGetValue(lowerId+2,out var last))
            {
                upperLength=V.Distance(first.pivot,middle.pivot)*16;
                lowerLength=V.Distance(middle.pivot,last.pivot)*16;
                float inherited=arm?body.tissueScale.x:body.tissueScale.y;
                if(inherited>0)girth*=inherited;
                else if(middle.Works)girth*=Mathf.Clamp(middle.bounds.size.x*16/18,.8f,1.3f);
            }
        }
        // A new leg in the normal pose should reach the same floor as the
        // original feet. Keep the requested length for deliberate anomalies.
        if(body.human && natural && ev.length==0 && size==1 && id is "Leg" or "Shin" &&
            down.y<-.6f && a.y>20 && body.nodes.TryGetValue(8,out var foot) && foot.Works)
        {
            float reach=(a.y-foot.bounds.min.y*16-7)/-down.y;
            float factor=Mathf.Clamp(reach/(levels==3?upperLength+lowerLength:lowerLength),.8f,1.35f);
            upperLength*=factor;lowerLength*=factor;
        }
        var forward=V.ProjectOnPlane(V.forward,down).normalized;
        if(forward==V.zero)forward=V.up;
        bool humanLimb=body.human && id is not ("Mantis" or "BirdLeg" or "BirdFoot" or "Hook" or "Paw" or "Hoof");
        if(levels>=3)
        {
            V b=a+(down+forward*(id=="BirdLeg"?-.5f:.16f)).normalized*upperLength*size*lengthScale;
            var upper=New(parent,a,arm?"Плечо":"Бедро",arm?K.Arm:K.Leg);
            upper.axis=(b-a).normalized;
            t=Tube(upper.id,a,b,(arm?6:8)*girth,5*girth,coat,start:t,bend:V.right*direction.x*3*size,bulge:2.4f*girth,
                segment:humanLimb?(arm?S.UpperArm:S.Thigh):null,girth:girth,front:forward);
            parent=upper.id;a=b;
        }
        if(levels>=2 && ev.error!=GrowthError.Skip)
        {
            V b=a+(down+forward*(arm?.67f:-.17f)).normalized*lowerLength*size*lengthScale;
            var lower=New(parent,a,arm?"Предплечье":"Голень",arm?K.Forearm:K.Shin);
            lower.axis=(b-a).normalized;
            lower.low=new V(arm?-140:0,-20,-12);lower.high=new V(arm?0:145,20,12);
            t=Tube(lower.id,a,b,5.5f*girth,3.8f*girth,shin,start:t,bulge:(arm?1.45f:2.2f)*girth,
                segment:humanLimb?(arm?S.Forearm:S.Shin):null,girth:girth,front:forward);
            parent=lower.id;a=b;
        }
        var end=New(parent,a,arm?"Кисть":"Стопа",arm?K.Hand:K.Foot);
        var axis=arm?down:forward;
        if(!arm && natural)axis=(V.forward+V.right*down.x*.65f).normalized;
        end.axis=axis;end.foot=!arm;end.hand=arm && ev.error!=GrowthError.Skip;
        if(paw!=null)
        {
            float scale=size/.48f;
            V ankle=a;
            if(levels==1)
            {
                float span=ev.length>0?Mathf.Clamp(ev.length,2,48):paw.bounds.extents.x*16+1;
                ankle+=direction*span*scale;
                if(natural && target.id==paw.parent)ankle.y=paw.pivot.y*16;
                t=Tube(end.id,a,ankle,3.8f*girth,3.4f*girth,shin,0,t);
            }
            end.title=paw.title.Contains("копыт")?"Копыто":"Лапа";
            if(Profile(end,paw,ankle,t,scale))return;
        }
        float palmLength=arm?10:15;
        if(levels==1 && ev.length>0)palmLength=Mathf.Clamp(ev.length,3,48);
        var palm=a+axis*palmLength*size;
        if(!arm && natural)palm+=(V.down*(levels==1?7:4)+V.right*down.x*(levels==1?12:2))*size;
        if(id=="Hoof")
        {
            Tube(end.id,a,a+down*10*size+axis*4*size,4*size,6.8f*size,85,M.Horn,t);
            return;
        }
        if(id=="Paw")
        {
            V pad=V.Lerp(a,palm,.75f);
            t=Tube(end.id,a,pad,3*size,4.5f*size,M.Skin,0,t,.8f,bulge:2*size);
            for(int i=-1;i<=1;i++)
            {
                V toe=pad+V.right*i*3*size;
                Tube(end.id,toe,toe+axis*5*size,2*size,size,M.Horn,0,t,bulge:1.1f*size);
            }
            return;
        }
        int skin=id=="BirdFoot"?87:id is "Hook" or "Mantis"?M.Chitin:M.Skin;
        t=Tube(end.id,a,palm,4*girth,(arm?5:6.5f)*girth,skin,82,t,.68f,bulge:.8f*girth,
            segment:humanLimb?(arm?S.Palm:S.Foot):null,girth:girth,front:arm?forward:-down);
        if(ev.error==GrowthError.Skip)return;
        int count=id is "BirdFoot" or "Hook"?3:arm?body.fingers:5;
        if(ev.digits>0 && arm)count=Mathf.Clamp(ev.digits,1,8);
        V across=V.ProjectOnPlane(V.right,axis).normalized;
        if(across==V.zero)across=V.up;
        V curl=arm?forward:humanLimb?-down:V.up;
        for(int i=0;i<count;i++)
        {
            float s=count==1?0:2f*i/(count-1)-1;
            bool thumb=arm && count>=4 && i==(end.side<0?count-1:0);
            V root=palm+(across*s*(arm?3.4f:4.7f)-(thumb?axis*4:V.zero))*(humanLimb?girth:size);
            if(humanLimb && !arm)root+=down*2*girth;
            float length=humanLimb?HumanSection.DigitLength(i,count,arm,end.side):thumb?4:arm?9-2*Math.Abs(s):6-Math.Abs(s);
            V tip=root+(axis*length+across*s*(thumb?4:2)+curl*(arm?2:0))*size;
            var digit=New(end.id,root,thumb?"Большой палец":arm?"Палец":"Палец стопы",K.Finger);
            digit.axis=(tip-root).normalized;
            Tube(digit.id,root,tip,1.35f*size,.85f*size,skin,humanLimb?M.Bone:0,t,bend:curl*size,
                segment:humanLimb?S.Digit:null,girth:girth,front:curl);
        }
    }

    // Rest directions in sixteenths. The whips drape out past both hands,
    // the tail rises behind one shoulder and brings its jaws back to the front.
    // At most eight joints from the grip to the torso, matching Reach().
    static readonly V[] lashPath={
        new(14,3,15),new(10,-8,17),new(5,-18,14),new(1,-21,14),
        new(-6,-18,15),new(-10,-5,19),new(-8,8,18)
    };
    static readonly V[] tailPath={
        new(0,-3,-24),new(7,10,-23),new(11,19,-13),new(13,22,-2),
        new(10,22,10),new(7,14,21),new(1,3,24),new(-6,-14,19)
    };

    void Graspers(bool tail)
    {
        int roots=0;
        foreach(var n in body.nodes.Values)
            if(n.present && n.parent==target.id && n.program==id)roots++;
        int row=(tail?roots:roots/2)+ev.siteAttempt;
        var path=tail?tailPath:lashPath;
        // Leave time for the hooks within the 240-tick growth field.
        float s=Mathf.Min(tail?.96f:1.1f,FitScale(K.Torso)*(ev.error==GrowthError.Dwarf?.65f:1));
        int first=tail?((row&1)==0?1:-1):-1;
        for(int side=first;side<=1;side+=2)
        {
            V seat=tail?new V(.2f*side,body.human?-.57f+.26f*(row%4):.28f,-1):
                new V(.68f*side,body.human?.55f-.37f*(row%4):.06f,.94f);
            V a=Socket((target.bounds.center+V.Scale(target.bounds.extents,seat))*16+
                new V(ev.offsetX,ev.offsetY,0));
            int parent=target.id,t=0;
            for(int j=0;j<path.Length;j++)
            {
                var link=New(parent,a,recipe.title,K.Tentacle);
                V delta=path[j];
                delta.x*=side;
                V axis=link.axis=delta.normalized;
                V b=a+delta*s;
                bool last=j==path.Length-1;
                link.hand=last;
                if(last)link.force=tail?1.55f:1.3f;
                // A dark articulated dorsal ridge, or a row of fleshy suckers
                // on the inner edge. Both belong to the segment they decorate.
                V radial=V.ProjectOnPlane((tail?1:-1)*side*V.right,axis).normalized;
                float r=(tail?8.3f-.56f*j:6.1f-.48f*j)*s;
                V pad=(a+b)*.5f+radial*(r*.8f);
                if(tail)
                    Tube(link.id,pad,pad+(radial*6-axis*5)*s,r*.53f,.7f*s,M.Chitin,M.Bone,t+5);
                else for(int i=-1;i<=1;i++)
                {
                    V cup=pad+axis*(i*5*s);
                    Tube(link.id,cup,cup+radial*3*s,1.3f*s,2.4f*s,M.Gum,M.Clot,t+6+4*i);
                }
                t=Tube(link.id,a,b,r,last?r*1.35f:r*.91f,j==0?M.Raw:tail?M.Skin:M.Muscle,
                    tail?M.Bone:M.Tendon,t,bulge:.35f*s);
                if(last)for(int jaw=-1;jaw<=1;jaw+=2)
                {
                    V spread=tail?V.ProjectOnPlane(V.up,axis).normalized*jaw:radial*jaw;
                    int part=tail?New(link.id,b,"Створка хвоста",K.Pincer).id:link.id;
                    V hook=b+(axis*(tail?16:10)+spread*(tail?9:5))*s;
                    int end=Tube(part,b,hook,(tail?4.6f:2.8f)*s,2*s,tail?M.Chitin:M.Gum,
                        M.Bone,t,bend:spread*(tail?4:2)*s);
                    Tube(part,hook,hook+(axis*2-spread*(tail?7:4))*s,2*s,.6f*s,M.Enamel,0,end);
                }
                parent=link.id;
                a=b;
            }
            if(tail)break;
        }
    }

    void Plan()
    {
        if(id is "GroundSpur" or "WallHook"){AnchorSpines();return;}
        if(id is "LashArms" or "MawTail"){Graspers(id=="MawTail");return;}
        if(id is "HeartShield" or "LungShutters" or "BrainCrown"){OrganArmor();return;}
        if(id is "VaultLegs" or "BoneStilts"){SupportLegs();return;}
        if(id is "SpitFan" or "PitchMaw" or "SmokeHood"){SpitGlands();return;}
        if(id is "WatchBloom" or "RamYoke" or "Choir"){Sentinel();return;}
        var k=recipe.kind;
        V o=origin,d=outward;
        V across=V.Cross(d,Math.Abs(d.y)>.9f?V.forward:V.up).normalized;
        V up=V.Cross(across,d);
        Node Start()=>New(target.id,o,recipe.title,k);
        if(id=="ToolGraft")
        {
            // Tendons are part of the palm even before the first pickup.
            // Only the wrapping along the actual handle belongs to the mount.
            var cuff=Start();
            cuff.armor=.16f;
            V hub=o+d*3*size;
            int t=Tube(cuff.id,o,hub,2.1f*size,3.8f*size,M.Muscle,M.Tendon);
            for(int i=0;i<5;i++)
            {
                var radial=Quaternion.AngleAxis(i*72,d)*across;
                var tip=hub+(radial*3+d*4)*size;
                Tube(cuff.id,hub,tip,1.8f*size,1.1f*size,M.Tendon,0,t,bend:radial*2.7f*size);
            }
            return;
        }
        if(id is "Skin" or "Fold" or "Corn" or "Fur" or "Plate" or "Chitin" or "Scales" or "Shell" or "Armadillo" ||
            id=="Ribs" && LimbPart(Role(body,target)))
        {
            Mantle(Start(),d);
            return;
        }
        if(id is "Spine" or "SplitSpine" or "Snake"){Vertebrae(o,d);return;}
        if(id=="Feed")
        {
            // A lamprey-like disc fits a palm or paw without replacing its
            // entire cross-section with the two halves of a full-sized jaw.
            var disc=Start();disc.mouth=true;
            V rim=o+d*4.5f*size;
            int t=Tube(disc.id,o+d*.65f,rim,1.5f*size,4*size,M.Muscle,0,bulge:.6f*size);
            Tube(disc.id,rim,rim+d*2*size,4.4f*size,4*size,M.Gum,0,t,hollow:true);
            for(int j=0;j<8;j++)
            {
                V ray=Quaternion.AngleAxis(j*45,d)*across;
                V root=rim+(ray*3.35f+d)*size;
                Tube(disc.id,root,root+(d*2.35f-ray*1.6f)*size,size,.55f*size,M.Enamel,0,t+2);
            }
            return;
        }
        if(id is "Ear" or "Ears" or "Nose" or "Scent" or "Antenna"){Sense(Start(),o,d,across);return;}
        if(id is "Nails" or "Claw" or "Talon" or "Callus" or "Membrane"){Extremity(Start(),o,d);return;}
        if(id is "Fat" or "Vein" or "Vessel" or "Gill" or "Voice" or "Throat" or "Tendon" or "Web")
        {SoftLayer(Start(),o,d,across);return;}
        if(k==K.Torso && id=="Chest"){Ribs(Start(),d);return;}
        if(k==K.Torso && id=="Pelvis"){Pelvis(Start(),d,across,up);return;}
        if(id is "Ribs" or "Skull" && k==K.Armor)
        {
            var plate=Start();plate.armor=id=="Skull"?.48f:.32f;
            if(id=="Ribs")
            {
                if(ev.error==GrowthError.Substitute)
                {
                    plate.coating=M.Bone;
                    plate.armor=.21f;
                    plate.title+=" · кость";
                    body.status=plate.title+" · "+target.title;
                }
                Ribs(plate,d);
            }
            else Skull(plate,d,across,up);
            return;
        }
        switch(k)
        {
            case K.Arm:case K.Hand:case K.Forearm:case K.Leg:case K.Foot:case K.Shin:
                Limb(k is K.Arm or K.Hand or K.Forearm,k is K.Arm or K.Leg?3:k is K.Shin or K.Forearm?2:1,d);
                break;
            case K.Spike:case K.Finger:case K.Teeth:case K.Hair:
            {
                var n=Start();
                int count=id switch{
                    "Needles"=>28,"Hair"=>42,"Plume"=>17,"Touch"=>19,
                    "Thorn"=>9,"Fang"=>2,"Teeth"=>9,"Fangs"=>7,_=>1};
                float r=id switch{"Blade"=>6,"Horn"=>4,"Antler"=>3,"Spike"=>4,"Digit"=>2,"Plume"=>2,_=>1};
                float len=id switch{"Spike"=>24,"Horn"=>36,"Antler"=>39,"Digit"=>11,"Sting"=>24,
                    "Hair"=>14,"Touch"=>3,"Teeth"=>5,"Blade"=>29,
                    "Fang"=>11,"Needles"=>22,"Plume"=>16,"Thorn"=>9,"Fangs"=>8,_=>20};
                bool teeth=id is "Teeth" or "Fangs" or "Fang";
                float spreadWidth=teeth?(id=="Fang"?5:8)*size:0;
                if(teeth)
                {
                    V left=Socket(o-across*spreadWidth),right=Socket(o+across*spreadWidth);
                    Tube(n.id,left,right,2.3f*size,2.3f*size,M.Gum,M.Bone,bend:d*3*size);
                }
                if(id=="Digit" && ev.heritable)body.fingers=Math.Min(8,body.fingers+1);
                if(ev.length>0 && k==K.Hair)len=ev.length;
                for(int i=0;i<count;i++)
                {
                    float f=(i-(count-1)*.5f);
                    bool spread=k==K.Hair || id=="Thorn";
                    V root=spread?Socket(o+(across*rng.Next(-10,11)+up*rng.Next(-8,9))*size):o+across*f*2.15f;
                    V tip=root+(d+(spread?across*rng.Next(-4,5)*.09f:V.zero))*len*size;
                    if(teeth)
                    {
                        float offset=f*2/(count-1);
                        root=Socket(o+across*offset*spreadWidth)+d*(1.6f-offset*offset)*size;
                        tip=root+(d*.5f-up)*len*size*(.83f+.17f*Math.Abs(offset));
                    }
                    var curve=id is "Antler" or "Horn"?up*3:V.zero;
                    int surface=id switch{
                        "Horn"=>M.Horn,"Sting"=>M.Chitin,
                        "Thorn"=>90,"Digit"=>M.Skin,"Teeth" or "Fangs" or "Fang"=>M.Enamel,
                        _=>k==K.Hair?M.Fur:M.Bone};
                    Tube(n.id,root,tip,r*size,id=="Digit"?1.5f:id=="Spike"?1:.65f,surface,
                        k==K.Hair || teeth?0:surface==M.Horn?85:M.Bone,teeth?5+i%4:i%4,id is "Blade" or "Plume"?.24f:1,curve,
                        segment:body.human && id=="Digit"?S.Digit:null,girth:size,front:up);
                    if(id=="Antler")for(int j=1;j<=4;j++)
                    {
                        V basePoint=V.Lerp(root,tip,j*.18f)+curve;
                        Tube(n.id,basePoint,basePoint+d*12+across*(j%2==0?11:-11),1.6f,.7f,82,82,j*6);
                    }
                }
                break;
            }
            case K.Joint:
            {
                target.program=id;
                if(id=="Reverse"){var low=target.low;target.low=-target.high;target.high=-low;target.axis=V.back;}
                if(id=="Loose"){target.low-=V.one*40;target.high+=V.one*40;}
                if(id is "Fuse" or "Cramp"){target.low*=.1f;target.high*=.1f;target.control*=.6f;}
                if(id=="Reflex")target.control=.1f;
                if(id is "Light" or "Compress")
                {
                    int i=0;
                    body.EditBlocks().RemoveAll(b=>b.partId==target.id && (id=="Compress"?ResidentModel.Soft(b.materialId):M.IsBone(b.materialId)) && ++i%3==0);
                }
                if(id=="Elbow")
                {
                    var elbow=Start();
                    elbow.pivot=target.bounds.center;
                    foreach(var child in body.nodes.Values)if(child!=elbow && child.parent==target.id)child.parent=elbow.id;
                    body.EditBlocks();
                    for(int i=0;i<body.blocks.Count;i++)
                    {
                        var b=body.blocks[i];
                        if(b.partId==target.id && b.Box.center.y<elbow.pivot.y){b.partId=elbow.id;body.blocks[i]=b;}
                    }
                }
                Tube(target.id,target.pivot*16,target.pivot*16+V.down*4,4,3,id=="Fuse"?82:80);
                break;
            }
            case K.Shed:
                if(id=="Drop")
                {
                    if(target.parent==0 && (target.id==14 || !body.human)){body.status="Нельзя сбросить всё тело";return;}
                    body.detached=Branch(body,target.id);
                    body.Sever(target.id);
                }
                else body.removed=body.EditBlocks().RemoveAll(b=>b.partId==target.id &&
                    (id=="Shed"?b.materialId<=8 || b.materialId==81:ResidentModel.Garment(b.materialId) || b.materialId<=8));
                break;
            case K.Plate:case K.Muscle:case K.Armor:case K.Tendon:
            {
                int mat=id switch{"Wood"=>90,"Camo"=>M.Skin,
                    "Clot" or "Crust"=>89,"Dense"=>82,"Strap"=>M.Tendon,
                    _=>k is K.Plate or K.Armor?82:80};
                int count=id switch{"Exposed"=>6,"Muscle"=>3,_=>1};
                float width=id switch{"Dense"=>5,"Uneven"=>9,
                    "Fast"=>3,"Firm"=>4,"Muscle"=>6,
                    "Crust"=>8,"Clot"=>3,_=>k==K.Tendon?1.5f:5};
                var n=Start();
                n.force=id switch{"Muscle"=>1.32f,"Firm"=>1.18f,"Uneven"=>1.4f,"Fast"=>1.12f,
                    "Exposed"=>1.35f,"Strap"=>1.26f,_=>1};
                n.armor=id switch{"Wood"=>.43f,"Dense"=>.25f,"Camo"=>.03f,
                    _=>k==K.Armor?.32f:k==K.Plate?.12f:0};
                if(k==K.Muscle || id=="Strap")
                {
                    Muscle(n,o,d,across,width,count);
                    break;
                }
                V axis=target.axis==V.zero?V.up:target.axis;
                float length=Mathf.Clamp(target.bounds.size.y*6,5,21);
                if(id=="Dense")
                {
                    o=target.bounds.center*16;
                    V a=Socket(o-axis*length,true),b=Socket(o+axis*length,true);
                    Tube(n.id,a,b,3.8f*size,3.8f*size,M.Bone,M.Marrow,bulge:1.6f*size);
                    break;
                }
                for(int i=0;i<count;i++)
                {
                    V root=o+across*((i-(count-1)*.5f)*3);
                    // A thin curved strip can otherwise clear the surface
                    // completely between its tips. Connect the midpoint to
                    // the sampled tissue before spreading the two ends.
                    if(ev.freeSite && width*size*.4f<2)
                        Tube(n.id,root,root+d*2,1.3f,1,mat,0);
                    Tube(n.id,root-axis*length,root+axis*length,width*size,width*.75f*size,mat,0,i,
                        .4f,d*2);
                }
                break;
            }
            default:Organic(k,o,d,across,up);break;
        }
    }

    void Organic(K k,V o,V d,V across,V up)
    {
        Node Start()=>New(target.id,o,recipe.title,k);
        switch(k)
        {
            case K.Eye:
            {
                int count=id=="Eyes"?3:id is "Facet" or "Chameleon" or "Sucker"?2:1;
                float r=id switch{"Facet"=>4,"BigEye"=>6,_=>3};
                for(int i=0;i<count;i++)
                {
                    var n=Start();
                    n.eye=k==K.Eye && id!="Sucker";
                    n.hand=id=="Sucker";
                    V a=o+across*((i-(count-1)*.5f)*r*2.6f*size);
                    if(id=="Eyes")a=o+(i==0?up*5:across*(i==1?-4:4)-up)*size;
                    if(n.eye)
                    {
                        n.pivot=Socket(a)/16;
                        Eye(n,n.pivot*16,(d+(a-o)*.04f).normalized,r*size);
                        continue;
                    }
                    a=Socket(a);n.pivot=a/16;
                    V tip=a+d*4*size;
                    var t=Tube(n.id,a,tip,2*size,3.8f*size,M.Gum,0,hollow:true);
                    Tube(n.id,tip,tip+d*size,3.7f*size,4*size,M.Raw,0,t,hollow:true);
                }
                break;
            }
            case K.Jaw:case K.Mouth:case K.Pincer:
                Jaws(k,o,d,across,up);
                break;
            case K.Organ:case K.Sac:case K.Bud:
            {
                int m=id switch{
                    "Brain" or "ShiftBrain"=>57,"Lung" or "Breathe"=>58,"Outside"=>83,"Heart" or "Pulse"=>60,
                    "Liver"=>61,"Stomach"=>62,"Gut"=>63,"Blood" or "Jet" or "Pool" or "Absorb"=>89,
                    "Acid" or "Slime" or "Spore"=>M.Raw,"Oil" or "Ink"=>M.Clot,"Water" or "Electric" or "Ray"=>M.Tendon,
                    "Gas" or "Air" or "Silk" or "Foam"=>83,"Sand" or "Fire" or "Blast" or "Fruit"=>M.Muscle,
                    "Kidney"=>61,"Embryo"=>M.Raw,_=>83};
                if(id is "ShiftBrain" or "Move" or "Extrude" or "Pulse" or "Breathe")
                {
                    if(id is "Move" or "Extrude")m=60;
                    int organ=m-40;
                    if(body.nodes.TryGetValue(organ,out var old) && old.present)
                    {
                        o=old.bounds.center*16;
                        if(id is "Breathe" or "Pulse")
                        {
                            old.capacity*=1.35f;
                            Tube(old.id,o,o+d*8,6,7,m,0);
                            break;
                        }
                        if(id=="Extrude")o=Socket(old.bounds.center*16+d*target.bounds.size.magnitude*16);
                        body.EditBlocks().RemoveAll(b=>b.partId==organ);old.present=false;
                    }
                }
                float r=id switch{"Breathe" or "Embryo" or "Air"=>8,"Pulse" or "Blood" or "Pool"=>7,"Gut"=>3,
                    "Kidney" or "Fragment" or "Rate"=>4,"Blob" or "Star"=>6,_=>5};
                int count=id switch{"Outside" or "Kidney" or "Absorb"=>2,"Fruit" or "Spore"=>5,"Gut"=>4,_=>1};
                bool sack=k==K.Sac;
                for(int i=0;i<count;i++)
                {
                    var n=Start();n.capacity=r*r*r*.05f;n.fill=n.capacity*.5f;
                    V a=o+across*(i-(count-1)*.5f)*r*1.5f*size;
                    if(id is "ShiftBrain" or "Move")a+=across*6;
                    n.pivot=a/16;
                    if(id=="Outside")
                    {
                        V side=across*(i==0?-1:1);
                        a=Socket(o+(side*7+up*8)*size);n.pivot=a/16;
                        V lobe=a+(d*9+side*2-up*7)*size;
                        int stalk=Tube(n.id,a,lobe,3*size,2*size,M.Raw,M.Clot);
                        Tube(n.id,lobe+up*7*size,lobe-up*12*size,2*size,4*size,83,0,
                            stalk,.83f,side*2*size,true,4.4f*size);
                        for(int j=-1;j<=1;j++)
                        {
                            V vein=lobe+(side*j*4-up*(8-j*2)+d*4)*size;
                            Tube(n.id,lobe+up*6*size,vein,1.25f*size,.65f,M.Blood,0,stalk+5,bend:d*4*size);
                        }
                        continue;
                    }
                    if(sack && id!="Spore")
                    {
                        a=Socket(a);n.pivot=a/16;
                        Reservoir(n,a,d,across,up,r,m);
                        continue;
                    }
                    if(id is "Fruit" or "Spore")
                    {
                        a=Socket(a);n.pivot=a/16;
                        V stalk=a+(d*(i%2==0?6:11)+across*(i-2)*1.8f)*size;
                        int stem=Tube(n.id,a,stalk,1.6f*size,size,90,0,i);
                        Tube(n.id,stalk,stalk+V.up*5*size,3.8f*size,size,m,0,stem,bulge:2*size);
                        continue;
                    }
                    float radius=r*size;
                    V end=a+d*radius*1.55f;
                    if(id=="Gut")
                    {
                        a=o+up*(i-1.5f)*radius*1.65f;
                        n.pivot=a/16;
                        Tube(n.id,a-across*radius*2.7f,a+across*radius*2.7f,radius,radius*.9f,m,0,i*2,
                            bend:d*radius*(i%2==0?1:-1));
                        continue;
                    }
                    int t=Tube(n.id,a,end,radius*.65f,radius*.47f,m,0,i*2,
                        id=="Liver"?.62f:1,id=="Kidney"?across*radius*.52f:V.zero,
                        id is "Stomach" or "Lung",radius*.64f);
                    if(id is "Heart" or "Move" or "Extrude" or "Lung" or "Brain" or "ShiftBrain")
                    {
                        for(int s=-1;s<=1;s+=2)
                        {
                            V lobe=V.Lerp(a,end,.55f)+across*radius*s*.6f;
                            Tube(n.id,lobe-up*radius,lobe+up*radius,radius*.32f,radius*.45f,m,0,
                                i*2+2,bulge:radius*.43f);
                            Tube(n.id,lobe,a+up*radius*1.7f,radius*.26f,radius*.18f,
                                id=="Lung"?M.Tendon:M.Clot,0,t,bend:across*s*radius*.4f);
                        }
                    }
                }
                break;
            }
            case K.Head:
            {
                int parent=target.id,t=0;
                // A full-size skull can consume the whole cross-section of
                // a thin neck. Start a narrow branch even for the first head.
                bool fork=Role(body,target)==K.Neck;
                if(!fork || ev.freeSite)
                {
                    var neck=New(parent,o,"Шея",K.Neck);
                    neck.program="Neck";neck.axis=d;
                    var joint=o+d*(fork?26:18)*size;
                    t=Tube(neck.id,o,joint,(fork?2:6)*size,5*size);
                    parent=neck.id;o=joint;
                }
                var head=New(parent,o,recipe.title,K.Head);
                head.eye=head.mouth=true;
                head.low=new V(-38,-60,-30);head.high=new V(40,60,30);
                if(id=="CrossHead"){HumanFace(head,o,t);break;}
                if(Face(head,o,t))break;
                V center=o+(V.up*11+V.forward*3)*size;
                int face=Tube(head.id,o,center,6*size,11*size,81,82,t);
                Tube(head.id,center,center+V.up*10*size,11*size,7*size,81,body.human?57:83,face);
                for(int j=-1;j<=1;j+=2)
                {
                    V eye=center+(V.right*j*4.5f+V.forward*9)*size;
                    Tube(head.id,eye,eye+V.forward*3*size,2*size,1.3f*size,88,M.Pupil,face+2);
                }
                V chin=center+(V.down*6+V.forward*6)*size;
                Tube(head.id,chin,chin+V.forward*5*size,5*size,4*size,81,82,face,depth:.7f);
                Tube(head.id,chin+V.forward*5*size-V.right*3*size,chin+V.forward*5*size+V.right*3*size,
                    size,size,83,0,face+6);
                break;
            }
            case K.Torso:case K.Neck:case K.Fork:
            {
                if(id=="Trunk" && body.human && body.nodes.TryGetValue(14,out var torso) && torso.Works)
                {
                    var trunk=Start();
                    float scale=.6f*size;
                    V basePoint=o+d*(torso.bounds.extents.x*16*scale+3*size);
                    int t=Tube(trunk.id,o,basePoint,6*size,9*size,M.Muscle,64);
                    V offset=torso.pivot-torso.bounds.center;
                    offset.y+=torso.bounds.extents.y*.62f;
                    Profile(trunk,torso,basePoint+offset*16*scale,t,scale);
                    break;
                }
                if(id=="Abdomen")
                {
                    int parent=target.id,t=0;
                    V joint=o;
                    for(int i=0;i<4;i++)
                    {
                        var segment=New(parent,joint,recipe.title,k);
                        V next=joint+(d*10+V.down*(i*1.8f))*size;
                        float radius=(8-i)*size;
                        t=Tube(segment.id,joint,next,radius*.72f,radius*.65f,M.Chitin,M.Muscle,t,bulge:radius*.55f);
                        parent=segment.id;joint=next;
                    }
                    break;
                }
                int count=k==K.Fork?2:1;
                bool twin=id is "Twin" or "Half" or "Recursive";
                for(int i=0;i<count;i++)
                {
                    var n=Start();
                    float len=id switch{"BirdNeck"=>44,"Throat"=>9,"Trunk"=>51,"Half"=>25,
                        "Twin"=>i==0?32:22,_=>24};
                    float r=id switch{"Neck" or "BirdNeck"=>5,"Throat"=>4,
                        "Trunk"=>15,"Partial"=>8,_=>11};
                    V a=o;
                    V b=a+(d*len+across*(i-(count-1)*.5f)*22)*size;
                    if(twin)b+=up*(id=="Half"?21:id=="Twin"?14-i*11:10)*size;
                    n.axis=(b-a).normalized;
                    int t=Tube(n.id,a,b,r*.58f*size,r*(twin?.4f:1)*size,twin?M.Muscle:M.Skin,
                        k==K.Torso && body.human?64:M.Bone,i*3,bend:twin?d*4:V.forward*3,
                        bulge:(id=="Half"?5:twin?2:0)*size);
                    if(twin)
                    {
                        n.eye=true;n.mouth=true;
                        float scale=id=="Twin" && i==1?.46f:.66f;
                        if(!Face(n,b,t,scale))
                            Tube(n.id,b,b+V.up*10*size,9*size,7*size,M.Skin,body.human?57:83,t);
                        if(id=="Recursive")
                        {
                            V fork=b+(up*7+across*(i==0?-15:15))*size;
                            int next=Tube(n.id,b,fork,3*size,2*size,M.Raw,M.Bone,t+8);
                            Face(n,fork,next,.38f);
                        }
                    }
                }
                break;
            }
            case K.Wing:
            {
                int count=id=="Wings"?2:id=="Leaf"?4:1;
                for(int i=0;i<count;i++)
                {
                    int side=id=="Wing" && o.x<0?-1:i%2==0?1:-1;
                    V root=id=="Wings"?Socket(o+V.right*(side*target.bounds.extents.x*9)):o;
                    var n=New(target.id,root,recipe.title,k);
                    V v=(V.right*side+V.up*(id=="Wings"?.35f:.3f+i*.17f)+d*.38f).normalized;
                    V end=root+v*(id=="Leaf"?17:id=="Fin"?23:51)*size;
                    int mat=id=="Leaf"?86:id=="Fin"?91:body.human?M.Down:1;
                    bool feathered=id is "Wing" or "Wings";
                    int t=Tube(n.id,root,end,4*size,1.6f*size,mat,id=="Leaf"?90:M.Bone,bend:V.up*5);
                    if(feathered)
                    {
                        V shoulder=Socket(root+V.down*10*size);
                        V elbow=V.Lerp(root,end,.4f)+V.up*4*size;
                        Tube(n.id,shoulder,elbow,4*size,2.1f*size,M.Muscle,M.Tendon,bulge:2.1f*size);
                    }
                    for(int j=0;j<12;j++)
                    {
                        float f=(j+1)/12f;
                        V a=V.Lerp(root,end,f)+V.up*(20*f*(1-f));
                        int plume=feathered && j%2==0?body.human?85:2:mat;
                        V tip=a+(v*(.5f+f*.42f)+V.down*(1.3f-f*.55f))*(id=="Leaf"?7:id=="Fin"?13:26)*size;
                        Tube(n.id,a,tip,4.2f*size,1.2f*size,plume,0,(int)(t*f),.74f,bulge:1.8f*size);
                    }
                }
                break;
            }
            case K.Plant:case K.Spider:case K.Tentacle:case K.Tongue:
            {
                bool legs=k==K.Spider;
                int count=id switch{"Spider"=>8,"Centipede"=>14,"Radial"=>5,"Mycelium"=>12,"Root"=>6,
                    "Shoot"=>4,"Flower"=>8,"Vine"=>3,_=>1};
                int segments=legs?3:k==K.Tentacle?7:k==K.Plant?4:2;
                float width=id switch{"Tentacle" or "Proboscis"=>5,"Mycelium"=>1,"Root"=>2,_=>3};
                for(int i=0;i<count;i++)
                {
                    float angle=i*360f/count;
                    V dir=count==1?d:Quaternion.AngleAxis(angle,V.up)*V.right;
                    if(k==K.Plant && id!="Root")dir=(d+Quaternion.AngleAxis(angle,d)*across*.85f).normalized;
                    if(id=="Vine")dir=(d+across*(i-1)*.9f+V.down*.68f).normalized;
                    int side=i%2==0?1:-1;
                    float row=2f*(i/2)/Math.Max(1,count/2-1)-1;
                    if(legs && id!="Radial")dir=(d*.54f+V.right*side+V.up*row).normalized;
                    int parent=target.id,t=0;
                    V a=o;
                    if(legs && id!="Radial")a=Socket(o+new V(side*target.bounds.extents.x*8,row*target.bounds.extents.y*9,0));
                    for(int j=0;j<segments;j++)
                    {
                        var n=New(parent,a,recipe.title,k);
                        n.hand=j==segments-1 && id is "Tentacle" or "GrabTail" or "Proboscis";
                        n.foot=j==segments-1 && (legs || id=="Root");
                        float step=id switch{"Frog"=>32,"Tongue"=>7,"Lick"=>13,"Scorpion"=>9,"Flexible"=>10,
                            "Spider"=>22,"Centipede"=>14,"Radial"=>17,"Flower"=>4,_=>7};
                        V axis=dir;
                        if(legs)axis=j==0?dir:j==1?(dir*1.6f+d+V.up*.65f).normalized:
                            (V.down*1.65f+d+dir*.35f).normalized;
                        else if(k==K.Plant)axis=(dir*.7f+V.up*(id is "Root" or "Mycelium"?-1:1)).normalized;
                        else if(k==K.Tentacle)axis=(dir+V.up*(id=="Scorpion"?Mathf.Sin(j*.65f):.45f*Mathf.Cos(j))+
                            V.right*Mathf.Sin(j*.9f)*.38f).normalized;
                        n.axis=axis;
                        V b=a+axis*size*step;
                        int mat=k==K.Plant?id=="Flower" && j==3?87:86:k==K.Tongue?M.Gum:
                            legs || id=="Scorpion"?M.Chitin:id=="Vine"?86:id=="Tentacle"?83:81;
                        float radius=width*size*(k==K.Tentacle?1-.7f*j/segments:1);
                        if(id=="Tentacle")
                        {
                            V cup=V.ProjectOnPlane(V.down,axis).normalized;
                            V pad=(a+b)*.5f+cup*radius*.75f;
                            Tube(n.id,pad,pad+cup*2*size,radius*.35f,radius*.52f,M.Gum,M.Clot,t+3);
                        }
                        bool tail=id is "Tail" or "GrabTail" or "Scorpion";
                        if(tail)radius*=1.6f;
                        if(j==0 && (legs || tail || k==K.Tongue))
                            Tube(n.id,a,V.Lerp(a,b,.72f),radius*1.38f,radius,M.Muscle,M.Tendon,t,bulge:radius*.48f);
                        t=Tube(n.id,a,b,radius,radius*(j==segments-1?.32f:.88f),mat,
                            legs?85:tail?M.Bone:k==K.Tongue?M.Muscle:0,t,
                            k==K.Tongue?.6f:1,bend:k==K.Tongue?V.down*2*size:V.zero);
                        if(id=="Frog" && j==segments-1)
                            Tube(n.id,b,b+axis*4*size,4*size,2*size,M.Gum,0,t,bulge:size);
                        if(id=="Flower" && j==segments-1)
                            Tube(n.id,b,b+dir*6*size,2.2f*size,size,87,0,t,.52f,bulge:size);
                        if(id=="Scorpion" && j==6)Tube(n.id,b,b+V.forward*10,3,.6f,85,82,t);
                        parent=n.id;a=b;
                    }
                }
                break;
            }
            default:throw new InvalidOperationException("Неизвестный оператор "+k);
        }
    }
}
