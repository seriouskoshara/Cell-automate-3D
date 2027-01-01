using UnityEngine;

// Вспышка, искры, клочья одежды и сколы. Ни массы, ни попаданий по целям.
// Собственная последовательность не сдвигает разброс, гильзы и капли жидкости.
public partial class Projectiles
{
    struct Fleck
    {
        internal Vector3 p,v;
        internal Color color;
        internal float size,life,spin;
        internal bool spark;
    }

    readonly Fleck[] motes=new Fleck[256];
    internal int MoteCount {get;private set;}
    uint moteSeed=1057;
    float SampleMote()
    {
        moteSeed=CellRules.RuleBook.Mix(moteSeed+1);
        return (moteSeed&65535)/65535f;
    }

    void ScatterMotes(Vector3 at,Vector3 axis,Color color,int count,float spread,float speed,float size,bool spark)
    {
        if(count<=0 || axis.sqrMagnitude<.0001f || fp?.animateFragments==false)return;
        int budget=fp==null?motes.Length:Mathf.Min(motes.Length,fp.detailBudget-fp.DetailCount);
        if(MoteCount>=budget)return;
        var frame=Quaternion.FromToRotation(Vector3.forward,axis);
        float angle=SampleMote()*6.283185f;
        for(int i=0;i<count && MoteCount<budget;i++)
        {
            float u=SampleMote();
            var ray=(axis+Radial(frame,angle+i*2.399963f)*(spread*(.24f+.76f*u))).normalized;
            var tint=color*(.74f+.46f*SampleMote());
            tint.a=0;
            motes[MoteCount++]=new Fleck{
                p=at+ray*.12f,v=ray*(speed*(.5f+.67f*SampleMote()))+Vector3.up*(spark?2:5),
                color=tint,spark=spark,size=size*(.65f+.6f*u),spin=SampleMote()*360,
                life=(spark?.115f:.26f)*(1+SampleMote())
            };
        }
    }

    void MuzzleSpray(Flash f)
    {
        var axis=f.rotation*Vector3.forward;
        var hot=Color.Lerp(f.look.edge,new Color(1,.48f,.12f),.35f);
        ScatterMotes(f.tip,axis,hot,Mathf.RoundToInt((fromEyes?3:11)*f.pressure),
            .54f,(fromEyes?27:54)*f.pressure,fromEyes?.11f:.27f,true);
    }

    void SurfaceSpray(Vector3 at,Vector3 normal,byte id,Color accent,bool pellet)
    {
        if(id==0 || id>=reg.n || reg.kind[id]!=MatKind.Solid || !library || id>=library.materials.Count)return;
        var material=library.materials[id];
        bool metal=material.name is "Hull" or "Steel" or "ChainLink" or "Провод";
        bool glass=id==reg.glass;
        bool hot=metal || glass;
        var tint=metal?new Color(1,.47f,.095f):glass?new Color(.44f,.9f,1):accent;
        ScatterMotes(at,normal,tint,pellet?(hot?5:2):(hot?14:6),2.6f,hot?42:25,hot?.31f:.22f,true);
        if(!hot)ScatterMotes(at,normal,material.color,pellet?2:5,1.8f,16,.21f,false);
    }

    void StepMotes(float dt)
    {
        if(fp!=null)MoteCount=fp.animateFragments?Mathf.Clamp(fp.detailBudget-fp.DetailCount,0,MoteCount):0;
        if(MoteCount==0)return;
        float drag=Mathf.Exp(-2*dt);
        for(int i=MoteCount-1;i>=0;i--)
        {
            ref var f=ref motes[i];
            f.life-=dt;
            if(f.life<=0 || Move(ref f.p,ref f.v,dt,0,out _,out _))
            {
                f=motes[--MoteCount];
                continue;
            }
            f.v*=f.spark?drag*drag:drag;
            f.spin+=630*dt;
        }
    }

    void DrawMotes(float unit,ref int n)
    {
        for(int i=0;i<MoteCount;i++)
        {
            ref var f=ref motes[i];
            float fade=Mathf.Min(1,10*f.life);
            if(f.spark)
            {
                Streak(f.p-f.v*.037f,f.p,f.size,f.color,fade*2.85f);
                continue;
            }
            if(n==buf.Length){Draw(n,true);n=0;}
            colors[n]=f.color;
            buf[n++]=Matrix4x4.TRS(f.p*unit,Quaternion.Euler(f.spin,2*f.spin,.7f*f.spin),
                new Vector3(.65f,.43f,1.3f)*(f.size*fade*unit));
        }
    }
}
