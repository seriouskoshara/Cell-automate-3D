using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

// An assessment is read-only. Only actual elapsed practice changes control.
internal sealed partial class GrowthMotor
{
    internal V center,normal=V.up;
    internal float stability,reach,gripQuality,angle,learning=1;
    internal int supports,hand;
    internal int weakBone;
    internal float loadRatio,fractureSpeed=float.PositiveInfinity;
    internal bool graftGrip;
    internal bool canFire,controlChanged;
    internal string reason;
    // Per-range overrides. Runtime assessments don't allocate a profile.
    internal sealed class Roles
    {
        internal float hands=1,limbs=1,reach=1,force=1,reserve=1,stance=1,spread=1;
        internal int preferred;
        internal readonly HashSet<int> excluded=new();
    }
    internal Roles roles;
    internal int attacker,attackSupport,footCount;
    internal bool tool,rifle;
    internal bool UsesHands=>supports>footCount;
    internal bool Hopping=>supports==1 && footCount==1 && margin>=-.42f && drive>=.55f;
    internal bool Crawling=>supports>0 && !Hopping && (supports==1 || supports==2 && footCount==0);
    internal string Gait=>supports==0?"Нет опор":
        Hopping?"Подскоки":Crawling?"Ползком":footCount==0?"На руках":UsesHands?"Смешанный ход":"Ходьба";
    float drive;
    // Учитываем усилие независимых цепей. Приоритеты редактора меняют выбор,
    // но сами по себе не добавляют силы, равно как и пальцы одной кисти.
    internal float CruiseFactor=>supports==0?0:
        (Hopping?.73f:Crawling?.18f+.2f*(supports-1):supports==2 && footCount==1?.8f:1)*
        Mathf.Lerp(.35f,1,drive/supports);
    float coverage=1;
    internal float MoveFactor=>CruiseFactor*coverage;
    Bounds envelope;
    readonly List<(GrowthBody.Node tip,int root,float strength,float power,V pivot,float span,float folded)> ends=new();
    // Anatomy changes replace the assessment. Most limbs need no practice.
    List<GrowthBody.Node> training;
    internal Quaternion Pose=Quaternion.identity;

    internal static GrowthMotor Assess(GrowthBody body,TissueBody tissue=null,Roles roles=null,
        bool tool=false,bool rifle=false,int graftHand=0)
    {
        var m=new GrowthMotor{roles=roles};
        long mass=0;
        bool first=true;
        foreach(var n in body.nodes.Values)
        {
            if(!n.present)continue;
            if(n.volume>0)
            {
                if(first){m.envelope=n.bounds;first=false;}
                else m.envelope.Encapsulate(n.bounds);
            }
            if(n.control<1)(m.training??=new()).Add(n);
            m.center+=n.centroid*n.mass;
            mass+=n.mass;
            if(!body.Usable(n.id))continue;
            if(n.hand && (tissue==null || tissue.CanHold(n.id)))
            {
                float control=n.control,reach=n.bounds.extents.magnitude;
                int p=n.id;
                while(body.nodes.TryGetValue(p,out var joint) && joint.parent>0)
                {
                    control=Math.Min(control,joint.control*(1-joint.injury));
                    var parent=body.nodes[joint.parent];
                    if(parent.id==14 || parent.parent==0 && parent.id is not (1 or 2))break;
                    reach+=V.Distance(joint.pivot,parent.pivot);
                    p=joint.parent;
                }
                float fine=1;
                bool graft=false;
                foreach(var finger in body.nodes.Values)
                    if(finger.parent==n.id && finger.Works)
                    {
                        fine+=finger.program switch
                        {"Digit"=>.1f,"Nails"=>.04f,"Callus"=>.13f,"Web"=>-.12f,_=>0};
                        if(finger.program=="ToolGraft" && (tissue==null || tissue.Remaining(body,finger)>.25f))
                            graft=true;
                    }
                float quality=Mathf.Clamp01(control*Mathf.Clamp01(reach/2.5f)*Mathf.Clamp01(n.force)*fine);
                graft&=quality>=.32f;
                // A new, stronger hand cannot take a handle fused to a live one.
                bool pinned=graft && n.id==graftHand;
                bool better=graft!=m.graftGrip ? graft : quality>m.gripQuality || quality==m.gripQuality && n.id==13;
                if(pinned || better && !(m.graftGrip && m.hand==graftHand))
                {m.hand=n.id;m.gripQuality=quality;m.graftGrip=graft;}
                m.reach=Math.Max(m.reach,reach*control);
            }
            if(SupportEnd(body,n))m.AddSupport(body,n,tissue);
        }
        m.center/=Math.Max(1,mass);
        m.canFire=m.gripQuality>=.62f;
        if(m.canFire && m.hand>=32)
        {
            var n=body.nodes[m.hand];
            float reach=(n.bounds.center-n.pivot).magnitude;
            while(n.parent>=32 && body.nodes.TryGetValue(n.parent,out var parent))
            {reach+=V.Distance(n.pivot,parent.pivot);n=parent;}
            V mount=(body.nodes.TryGetValue(14,out var chest)?chest.bounds.center:m.center)+V.forward*2.7f+V.up*1.1f;
            m.canFire=V.Distance(n.pivot,mount)<reach+.3f;
        }
        m.reason=m.hand==0?"Нет рабочего хвата":m.canFire?"Доступен спуск":m.gripQuality<.62f?"Недостаточно контроля":"Рукоять вне досягаемости";
        m.Support(body,tissue);
        if(tool || rifle)m.Reserve(body,tool,rifle);
        m.Balance(body);
        m.AssessLoad(body,tissue);
        m.Capture(body);
        return m;
    }

    // Do not count individual segments of a tentacle or the elbow under
    // a healthy palm as separate legs. A severed end can become a stump.
    internal static bool SupportEnd(GrowthBody body,GrowthBody.Node n)
    {
        if(!n.present || !n.mature || n.volume<=0)return false;
        if(n.foot || n.hand || n.kind==GrowthKind.Pincer)return true;
        if(n.id<32)
        {
            if(!body.human)return n.id==AnimalModel.Tail;
            return n.id is 10 or 11 && !body.Usable(n.id+2);
        }
        if(n.kind is not (GrowthKind.Forearm or GrowthKind.Tentacle))return false;
        return !body.nodes.TryGetValue(n.id+1,out var child) || child.parent!=n.id ||
            !(child.hand || child.kind==GrowthKind.Tentacle) || !child.Works;
    }

    // Branches that share an upper arm/hip cannot carry two independent
    // loads, even if they end in different fingers, weapons or claws.
    static int Root(GrowthBody body,GrowthBody.Node n,out float control)
    {
        control=n.control*(1-n.injury);
        int trunk=body.human?14:AnimalModel.Body;
        while(n.parent>0 && n.parent!=trunk && body.nodes.TryGetValue(n.parent,out var parent))
        {
            n=parent;
            control=Mathf.Min(control,n.control*(1-n.injury));
        }
        return n.id;
    }

    void AddSupport(GrowthBody body,GrowthBody.Node n,TissueBody tissue)
    {
        if(roles?.excluded.Contains(n.id)==true)return;
        if(tissue!=null && !(n.foot?tissue.CanStep(n.id):n.hand?tissue.CanHold(n.id):tissue.Linked(n.id,true)))return;
        int root=Root(body,n,out float control);
        if(control<.1f)return;
        bool palm=n.kind==GrowthKind.Forearm || body.human && n.id is 10 or 11 ||
            n.hand && n.kind is not (GrowthKind.Tentacle or GrowthKind.Pincer);
        float weight=n.foot?1:palm?.78f*(roles?.hands??1):.62f*(roles?.limbs??1);
        if(weight<=0)return;
        float power=control*Mathf.Clamp(n.force,.25f,1.5f);
        V pivot=n.pivot;
        float span=0,folded=0;
        if(n.hand || n.foot)
        {
            var joint=n;
            for(int i=0;i<2 && joint.id!=root;i++)
            {
                var hinge=joint;
                do joint=body.nodes[joint.parent];
                while(joint.kind==GrowthKind.Joint && joint.id!=root);
                span+=V.Distance(pivot,joint.pivot);
                if(i==1)BendRange(joint,hinge,n,ref span,out folded);
                pivot=joint.pivot;
            }
        }
        ends.Add((n,root,weight*power,power,pivot,span,folded));
    }

    internal bool Fits(TissueBody tissue)
    {
        if(hand!=0 && !tissue.CanHold(hand) || supportHand!=0 && !tissue.CanHold(supportHand))return false;
        if(graftGrip)
        {
            bool attached=false;
            foreach(var finger in assessedBody.nodes.Values)
                if(finger.parent==hand && finger.program=="ToolGraft" && finger.Works &&
                    tissue.Remaining(assessedBody,finger)>.25f){attached=true;break;}
            if(!attached)return false;
        }
        foreach(var end in ends)
        {
            var n=end.tip;
            if(!(n.foot?tissue.CanStep(n.id):n.hand?tissue.CanHold(n.id):tissue.Linked(n.id,true)))return false;
        }
        return true;
    }

    int mainRoot,secondRoot;
    bool ReservedRoot(int root)=>root==mainRoot || root==secondRoot;
    internal bool Reserved(GrowthBody body,int id)=> (tool || rifle) && body.nodes.TryGetValue(id,out var n) &&
        ReservedRoot(Root(body,n,out _));

    internal int SupportFor(GrowthBody body,int id)
    {
        if(!body.nodes.TryGetValue(id,out var n))return 0;
        int root=Root(body,n,out _);
        foreach(var end in ends)
            if(end.root==root && planted.Contains(end.tip.id))return end.tip.id;
        return 0;
    }

    internal void Equip(GrowthBody body,TissueBody tissue,bool tool,bool rifle)
    {
        if(this.tool==tool && this.rifle==rifle)return;
        Reserve(body,tool,rifle);
        Balance(body);
        AssessLoad(body,tissue);
    }

    // Balance оставляет по одной опоре на независимую цепь. Вес делится
    // между цепями, но внутри каждой через все кости проходит одна сила.
    internal void AssessLoad(GrowthBody body,TissueBody tissue)
    {
        weakBone=0;loadRatio=0;fractureSpeed=float.PositiveInfinity;
        if(supports==0)return;
        float size=body.SizeFactor;
        float mass=Mathf.Max(.15f,tissue?.MassRatio(body)??body.MassRatio)*size*size*size;
        int trunk=body.human?14:AnimalModel.Body;
        foreach(int id in planted)
        {
            var n=body.nodes[id];
            var end=n.bounds.center;
            float joint=1;
            while(n.id!=trunk)
            {
                var role=GrowthRun.Role(body,n);
                float intact=(1-n.injury)*(tissue?.Remaining(body,n)??1);
                if(n.hand || n.foot || role==GrowthKind.Joint)joint=Mathf.Min(joint,intact);
                if(n.boneStrength>0 && role is GrowthKind.Arm or GrowthKind.Forearm or GrowthKind.Leg or GrowthKind.Shin)
                {
                    // Объём кости / длина звена в сетке 1/16. За единицу
                    // несущей способности взяты 5 клеток обычной кости (2,4).
                    float length=Mathf.Max(1,16*V.Distance(n.pivot,end));
                    float section=(float)n.boneStrength/(length*5*2.4f);
                    float capacity=section*size*size*Mathf.Min(joint,intact);
                    float ratio=mass/(supports*Mathf.Max(.001f,capacity));
                    if(ratio>loadRatio){loadRatio=ratio;weakBone=n.id;}
                }
                end=n.pivot;
                if(n.parent<=0 || !body.nodes.TryGetValue(n.parent,out n))break;
            }
        }
        // Пик нагрузки = вес × (1 + v²/12²). Защищаем высокий прыжок
        // (12,4 м/с) и единственную опору даже при статической перегрузке.
        if(supports>1 && loadRatio>0)
            fractureSpeed=Mathf.Max(13,12*Mathf.Sqrt(Mathf.Max(0,1/loadRatio-1)));
    }

    void Reserve(GrowthBody body,bool tool,bool rifle)
    {
        this.tool=tool;this.rifle=rifle;
        mainRoot=(tool || rifle) && hand!=0?Root(body,body.nodes[hand],out _):0;
        secondRoot=rifle && supportHand!=0?Root(body,body.nodes[supportHand],out _):0;
    }

    internal void Step(GrowthBody body,float dt,GrowthMotion motion=null)
    {
        if(dt<=0)return;
        coverage=Mathf.MoveTowards(coverage,motion?.Coverage??1,dt*3);
        Practice(body,dt);
    }

    internal void Practice(GrowthBody body,float dt)
    {
        if(training==null)return;
        foreach(var n in training)if(n.control<1 && body.Usable(n.id))
        {
            float before=n.control;
            n.control=Mathf.Min(1,n.control+dt*learning*(n.program=="Reflex"?.008f:.045f)*(1-n.injury));
            controlChanged|=n.control!=before;
        }
    }
}
