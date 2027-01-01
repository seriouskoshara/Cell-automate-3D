using UnityEngine;

internal sealed partial class GrowthEffects
{
    internal float hearing=1,call=1,memory=1,visionArc,smell,swim=1,lift,jump=1;
    internal float digestion,drain,stun,pull,venom,filter,heat,insulation,shock,learning=1;
    internal float blood,clot,traction=1,focus=1,conceal;
    internal bool gills;
    internal bool ram;
    internal float spring,choir;
    internal float heart=1,brain=1;

    // One organ may span many segments. Count a function at its origin, never
    // once per phalanx, cross section or tooth.
    internal void Adapt(GrowthBody body,GrowthBody.Node n)
    {
        if(string.IsNullOrEmpty(n.program))return;
        if(n.parent>0 && body.nodes.TryGetValue(n.parent,out var parent) && parent.program==n.program)return;
        float q=n.control*(1-n.injury);
        float tissue=1-n.injury;
        if((n.coating==GrowthBody.Fur || n.coating==body.HostTissue(GrowthBody.Undercoat)) && n.program!="Fur")
        {
            heat+=.18f*tissue;insulation+=.12f*tissue;pace-=.025f*tissue;
            return;
        }
        // The extra weight of ossified plating is already in the voxel mass.
        switch(n.program)
        {
            case "Hair": heat+=.025f*tissue;break;
            case "Fur":heat+=.16f*tissue;insulation+=.1f*tissue;break;
            case "Plume":lift+=.06f*tissue;break;
            case "Skin":heat+=.24f*tissue;break;
            case "Corn":insulation+=.28f*tissue;break;
            case "Fat":heat+=.09f*tissue;shock+=.08f*tissue;break;
            case "Fold":shock+=.07f*tissue;break;
            case "Web":swim+=.16f*q;break;
            case "Membrane":swim+=.36f*q;break;
            case "Ribs":shock+=(n.coating==0?.24f:.07f)*tissue;break;
            case "Skull":shock+=.15f*tissue;break;
            case "Armadillo":shock+=.21f*tissue;pace-=.08f*tissue;break;
            case "Shell":shock+=.38f*tissue;pace-=.14f*tissue;break;
            case "Wood":heat-=.22f*tissue;insulation+=.2f*tissue;break;
            case "Chitin":insulation+=.12f*tissue;shock+=.12f*tissue;break;
            case "Scales":filter+=.13f*tissue;break;
            case "Camo":conceal+=.42f*q;break;
            case "Firm":shock+=.06f*tissue;break;
            case "Exposed":heat-=.23f*tissue;filter-=.13f*tissue;break;
            case "Uneven":focus+=.18f*q;break;
            case "Voice":call+=.26f*q;break;
            case "Choir":choir+=q;call+=.35f*q;break;
            case "WatchBloom":visionArc+=.28f*q;break;
            case "RamYoke":ram|=q>=.45f;break;
            case "Throat":call+=.44f*q;air+=.1f*q;break;
            case "Ear":hearing+=.22f*q;break;
            case "Ears":hearing+=.48f*q;break;
            case "Nose":smell+=3*q;break;
            case "Scent":smell+=8*q;memory+=.2f*q;break;
            case "Touch":visionArc+=.15f*q;break;
            case "Antenna":visionArc+=.35f*q;hearing+=.15f*q;break;
            case "Look":visionArc+=.4f*q;break;
            case "Chameleon":visionArc+=.61f*q;break;
            case "Facet":visionArc+=.11f*q;break;
            case "Eyes":visionArc+=.12f*q;break;
            case "BigEye":senses+=.28f*q;focus-=.1f*q;break;
            case "Head":case "CrossHead":case "Twin":visionArc+=.5f*q;memory+=.24f*q;break;
            case "Brain":case "ShiftBrain":if(n.id>=32){learning+=.45f*tissue;memory+=.5f*tissue;}break;
            case "Heart":if(n.id==20)healing+=.65f*(n.capacity-1)*tissue;break;
            case "Kidney":filter+=.12f*tissue;break;
            case "Liver":if(n.id>=32)filter+=.38f*tissue;break;
            case "Stomach":if(n.id>=32)digestion+=.15f*tissue;break;
            case "Gut":if(n.id>=32)digestion+=.06f*tissue;break;
            case "OuterGut":digestion+=.34f*tissue;filter-=.12f*tissue;break;
            case "Blood":blood+=.32f*tissue;break;
            case "Pool":blood+=.2f*tissue;break;
            case "Vein":blood+=.13f*tissue;clot-=.2f*tissue;break;
            case "Vessel":blood+=.18f*tissue;clot+=.15f*tissue;break;
            case "Clot":clot+=.45f*tissue;break;
            case "Crust":filter+=.18f*tissue;clot+=.18f*tissue;break;
            case "Feed":drain+=.15f*q;break;
            case "Absorb":drain+=.2f*q;break;
            case "Root":traction+=.34f*q;break;
            case "Hook":traction+=.31f*q;break;
            case "Hoof":traction+=.13f*q;break;
            case "Paw":traction+=.22f*q;focus-=.06f*q;break;
            case "BirdFoot":traction+=.19f*q;break;
            case "BirdLeg":jump+=.21f*q;break;
            case "Jump":jump+=.62f*q;break;
            case "Tail":traction+=.15f*q;break;
            case "Light":lift+=.15f*tissue;shock-=.12f*tissue;break;
            case "Wing":lift+=.27f*q;break;
            case "Wings":lift+=.24f*q;jump+=.12f*q;break;
            case "Fin":swim+=.6f*q;break;
            case "Gill":gills=true;break;
            case "Snake":pace+=.13f*q;traction+=.2f*q;break;
            case "Compress":shock+=.14f*q;break;
            case "ShiftMouth":case "Cleft":visionArc+=.12f*q;break;
            case "Sucker":traction+=.12f*q;break;
            case "Leaf":healing+=.06f*tissue;break;
            case "Shoot":healing+=.045f*tissue;break;
            case "Fruit":if(n.fill>0)healing+=.1f*tissue;break;
            case "Mycelium":traction+=.055f*q;break;
            case "Flower":smell+=.7f*q;break;
        }
    }

    // A planted stinger or a spare tentacle cannot poison or pull a victim
    // struck by an unrelated limb. Count a segmented appendage just once.
    void AdaptStrike(GrowthBody body,GrowthBody.Node n)
    {
        if(body.nodes.TryGetValue(n.parent,out var parent) && parent.program==n.program)return;
        float q=n.control*(1-n.injury);
        switch(n.program)
        {
            case "Hoof":stun+=.25f*q;break;
            case "VaultLegs":stun+=.32f*q;break;
            case "BoneStilts":stun+=.18f*q;break;
            case "RamYoke":stun+=.55f*q;break;
            case "Fang":case "Sting":case "Scorpion":venom+=(n.program=="Fang"?2:5)*q;break;
            case "Thorn":case "Needles":venom+=1.2f*q;break;
            case "Horn":case "Antler":case "Beak":stun+=.4f*q;break;
            case "Pincer":case "Mandible":case "Mantis":stun+=.24f*q;break;
            case "Croc":case "Gap":case "SnakeJaw":case "Muzzle":stun+=.28f*q;break;
            case "Talon":case "Claw":case "Blade":drain+=.035f*q;break;
            case "LashArms":pull+=1.2f*q;break;
            case "MawTail":pull+=1.8f*q;stun+=.25f*q;break;
            case "Frog":case "Tongue":case "Lick":case "GrabTail":case "Tentacle":case "Vine":
            case "Flexible":case "Proboscis":pull+=(n.program=="Frog"?1.2f:.5f)*q;break;
        }
    }

    internal void Systems(GrowthBody body,bool voxelDamage=false)
    {
        if(body.human && !voxelDamage)
        {
            heart=body.Function("Heart")+body.Function("Move")+body.Function("Extrude");
            brain=body.Function("Brain")+body.Function("ShiftBrain");
            float circulation=Mathf.Clamp(heart,.15f,1);
            pace*=Mathf.Lerp(.3f,1,circulation);
            learning*=Mathf.Clamp(brain,.08f,1);
            focus*=1+Mathf.Max(0,1-brain)*2;
            if(body.Function("Liver")<.5f)filter-=.18f;
            healing=healing*circulation+blood;
        }
        focus=Mathf.Clamp(focus,.55f,3);
        hearing=Mathf.Min(hearing,2.4f);
        visionArc=Mathf.Min(visionArc,1.8f);
        air=Mathf.Clamp(air,0,3);
        jump=Mathf.Min(1.85f,jump);
        swim=Mathf.Min(2.5f,swim);
        traction=Mathf.Clamp(traction,.1f,2);
    }

    internal float Resistance(DamageType type)=>Mathf.Clamp(type switch
    {
        DamageType.Fire=>heat,DamageType.Blast=>shock,DamageType.Electric=>insulation,
        DamageType.Chemical=>filter,_=>0
    },-.6f,.85f);
}
