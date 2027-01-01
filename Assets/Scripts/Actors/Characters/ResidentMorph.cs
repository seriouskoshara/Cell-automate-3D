using System;
using UnityEngine;
using VillageAppearance;

[Serializable]
public struct MorphBinding
{
    public enum Target { TorsoGirth, LungVolume, LegGirth, LegLength }
    public Mutation source;
    public Target target;
    [Tooltip("Прибавка за уровень в тысячных от исходного размера. 100 означает +10%.")]
    [Min(0)] public int perLevel;

    public MorphBinding(Mutation m,Target t,int n){source=m;target=t;perLevel=n;}
    public static MorphBinding[] Default() => new[]{
        new MorphBinding(Mutation.Vitality,Target.TorsoGirth,70),
        new MorphBinding(Mutation.Vitality,Target.LungVolume,220),
        new MorphBinding(Mutation.Haste,Target.LegGirth,90),
        new MorphBinding(Mutation.Haste,Target.LegLength,80)
    };
    public static Rules Compile(MorphBinding[] bindings)
    {
        bindings??=Default();
        var result=new Rules {rules=new Binding[bindings.Length]};
        for(int i=0;i<bindings.Length;i++)
        {
            var b=bindings[i];
            result.rules[i]=new Binding {source=b.source.ToString(),target=BodyShape.Channel((int)b.target),
                perLevel=Math.Max(0,b.perLevel)};
        }
        return result;
    }
}

// Bounds on representation only. The simulation always keeps full levels and values.
public readonly struct ResidentMorph
{
    public readonly int extra, torso, lungs, legs;
    internal ResidentMorph(ResidentLook look,int extra,int torso,int lungs,int legs)
    {
        this.extra=Mathf.Clamp(extra,0,Mathf.RoundToInt(look.BaseHeight*(40f/192)));
        this.torso=Mathf.Clamp(torso,0,300);
        this.lungs=Mathf.Clamp(lungs,0,850);
        this.legs=Mathf.Clamp(legs,0,400);
    }
    public ResidentMorph(ResidentLook look,BodyShape shape)
    {
        int Get(string k,int limit)=>Mathf.Clamp(shape?.Permille(k)??0,0,limit);
        extra=Mathf.RoundToInt(look.BaseHeight*(80f/192)*Get("legs.length",500)*.001f);
        torso=Get("torso.girth",300);
        lungs=Get("lungs.volume",850);
        legs=Get("legs.girth",400);
    }
    public static ResidentMorph Preview(ResidentLook look,MorphBinding[] bindings,int vitality,int haste)
    {
        return Preview(look,bindings,m=>m==Mutation.Vitality?vitality:m==Mutation.Haste?haste:0);
    }

    public static ResidentMorph Preview(ResidentLook look,MorphBinding[] bindings,Func<Mutation,int> levels)
    {
        var shape=new BodyShape(0);
        shape.Accept(BodyShape.Describe(0,0,MorphBinding.Compile(bindings),
            key=>levels((Mutation)Enum.Parse(typeof(Mutation),key))));
        return new ResidentMorph(look,shape);
    }
}

internal sealed partial class VillagePopulation
{
    Rules morphRules=MorphBinding.Compile(null);
    internal sealed partial class Creature
    {
        internal BodyShape shape;
        internal ResidentMorph morph;
        internal BlockModel dressed;
        internal ToolKind dressedTool;
        internal bool resizing;
        internal float DesiredHeight => (resident?.hasLook==true ? resident.look.HeightCells(morph.extra) : profile.height)*sizeFactor;
    }

    void UpdateShape(Creature c)
    {
        if(c.resident?.hasLook!=true)return;
        c.shape??=new BodyShape(c.id);
        int Level(string id)=>c.Level((Mutation)Enum.Parse(typeof(Mutation),id));
        if(!c.shape.Accept(BodyShape.Describe(c.id,c.cycle,morphRules,Level)))return;
        if(c.shape.Pending==Rebuild.None)return;
        c.morph=new ResidentMorph(c.resident.look,c.shape);
        c.resizing=true;
    }

    void ApplyShape(Creature c)
    {
        if(!c.resizing || c.body==null || !c.Alive || c.growing>0)return;
        float height=c.DesiredHeight*vs;
        if(height>c.body.height && PlayerController.Blocked(world,registry,c.body.pos,vs,c.body.radius,height,out _))return;
        c.body.height=height;
        ReleaseLook(c);
        ChangeModel(c);
    }
}
