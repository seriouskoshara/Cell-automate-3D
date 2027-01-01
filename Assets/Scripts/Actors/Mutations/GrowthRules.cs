using K=GrowthKind;
using Node=GrowthBody.Node;

internal sealed partial class GrowthRun
{
    // Family names guide combinations and simulation effects only.
    internal static string Slot(string program)=>program switch
    {
        "Eye" or "Eyes" or "BigEye" or "Night" or "Look" or "Chameleon" or "Facet"=>"Eye",
        "Ear" or "Ears"=>"Ear",
        "Nose" or "Scent" or "Proboscis"=>"Nose",
        "Jaw" or "Cleft" or "Chin" or "Muzzle" or "Mandible" or "SnakeJaw" or "Croc" or
            "Mouth" or "Gap" or "InnerMouth" or "ShiftMouth" or "Beak"=>"Mouth",
        "Teeth" or "Fang" or "Fangs"=>"Teeth",
        "Lick" or "Frog" or "Tongue"=>"Tongue",
        "Horn" or "Antler"=>"Horn",
        "Acid" or "Sand"=>"Acid",
        "Arm" or "Mantis"=>"Arm",
        "Leg" or "BirdLeg" or "Jump" or "VaultLegs" or "BoneStilts"=>"Leg",
        "Foot" or "Paw" or "Hoof" or "BirdFoot" or "Hook"=>"Foot",
        "Hand" or "Pincer" or "CrossHand"=>"Hand",
        "Nails" or "Claw"=>"Claw",
        "Neck" or "BirdNeck"=>"Neck",
        "Twin" or "Half" or "Recursive" or "Trunk"=>"Twin",
        "Chest" or "Ribs"=>"Ribs",
        "SplitSpine" or "Snake" or "Spine"=>"Spine",
        "Spike" or "Blade" or "Thorn"=>"Spike",
        "Skin" or "Scales" or "Chitin" or "Wood"=>"Skin",
        "Fur" or "Needles" or "Plume"=>"Fur",
        "Shell" or "Armadillo"=>"Shell",
        "Tail" or "GrabTail" or "MawTail" or "Scorpion" or "Abdomen"=>"Tail",
        "Wing" or "Wings"=>"Wing",
        "Spider" or "Centipede" or "Radial"=>"Spider",
        "Muscle" or "Firm" or "Uneven"=>"Muscle",
        "Tentacle" or "Flexible" or "LashArms" or "Vine"=>"Tentacle",
        "Move" or "Extrude"=>"Move",
        _=>program
    };

    // Structural operations need an existing organ. New growth has no
    // per-host or per-species quota. Part IDs still fit the pose buffers.
    static bool Fits(GrowthBody b,GrowthRecipe r,Node host)
    {
        if(r.kind==K.Divide)return true;
        if(r.id is "HeartShield" or "LungShutters" or "BrainCrown")return FitsOrganArmor(b,r.id,host);
        if(r.id=="WatchBloom")return host.id==(b.human?5:AnimalModel.Head) && b.next+3<=512;
        // The whole chain must fit. Neither the shoulders nor the sacrum
        // depend on a surviving arm or leg.
        int parts=r.id switch
        {
            "LashArms"=>14,"MawTail"=>10,"VaultLegs"=>6,"BoneStilts"=>12,
            "SpitFan" or "Choir"=>2,"PitchMaw" or "SmokeHood" or "RamYoke"=>1,_=>0
        };
        if(parts!=0)return host.id==(b.human?14:AnimalModel.Body) && b.next+parts<=512;
        if(r.id=="Drop" && host.parent==0 && (host.id==14 || !b.human))return false;
        if(b.next>=512 && r.kind is not (K.Joint or K.Shed or K.Extend))return false;
        if(r.id=="ToolGraft")return host.hand || !b.human && Role(b,host)==K.Foot;
        if(r.id=="Merge")return host.id==(b.human?14:AnimalModel.Body);
        if(r.id is "Pulse" or "Breathe" or "Move" or "Extrude" or "ShiftBrain")
        {
            int organ=r.id=="Breathe"?18:r.id=="ShiftBrain"?17:20;
            return b.nodes.TryGetValue(organ,out var old) && old.parent==host.id && b.Usable(organ);
        }
        return true;
    }

    // A second tip is part of the same growth, not another execution of an
    // arbitrary program (a jaw, complete head or organ transfer, for example).
    internal static bool CanBranch(string id)=>id is "Spike" or "Blade" or "Thorn" or "Sting" or "Vein" or "Strap";
    internal static bool CanSubstitute(string id)=>id is "Skin" or "Corn" or "Fold" or "Plate" or "Chitin" or
        "Armadillo" or "Shell" or "Scales" or "Ribs";
}
