using System;

internal readonly struct TrailDose
{
    internal readonly BarrelBlock type;
    internal readonly float amount;
    internal readonly bool side;
    internal TrailDose(BarrelBlock type,float amount,bool side=false) { this.side=side; this.type=type; this.amount=amount; }
}

// Один проход как для прогноза, так и для стрельбы. Состав следов нужен только снимку.
internal sealed class ShotProgram
{
    GunRound[] current=new GunRound[Shotgun.Limit], next=new GunRound[Shotgun.Limit];
    bool capture,alternate,subset,amplify,defer;
    readonly bool[] amplified=new bool[Shotgun.Limit];
    uint seed;
    GunStep? previous;
    internal int Count { get; private set; }
    internal GunRound First=>current[0];
    internal float OuterSlope(int total)
    {
        float max=0;
        for(int i=0;i<total;i++)
        {
            var (x,y)=Shotgun.Shot.SplitOffset(i,total,current[i]);
            max=Math.Max(max,x*x+y*y);
        }
        return MathF.Sqrt(max);
    }
    internal float ContactEnergy { get; private set; }
    internal float DangerRadius { get; private set; }
    internal GunRound[] Snapshot()
    {
        var result=new GunRound[Count];
        Array.Copy(current,result,Count);
        return result;
    }

    internal void Begin(GunRound r,ArtifactRack rack,int side,bool snapshot)
    {
        Count=1;
        capture=snapshot;
        current[0]=r;
        previous=null;
        alternate=subset=amplify=defer=false;
        Run(rack,side,GunNode.Receiver);
        previous=null;
        // Верхние пределы защищают обход сетки от экспоненциального роста работы.
        ref var first=ref current[0];
        first.speed=Math.Clamp(first.speed,1,960);
        first.radius=Math.Min(first.radius,16);
        first.volume=Math.Min(first.volume,64);
        first.size=Math.Min(first.size,2);
        first.rate=Math.Min(first.rate,8);
        first.duration=Math.Clamp(first.Duration,.1f,8);
        first.elasticity=Math.Min(first.elasticity,1);
        first.gravity=Math.Min(first.gravity,256);
    }
    internal void Barrel(ArtifactRack rack,int side,int skip=-1,uint shot=0)
    {
        seed=shot+17;
        Run(rack,side,GunNode.Barrel,skip);
        if(First.payload==GunCard.Buckshot) Scatter();
        ContactEnergy=DangerRadius=0;
        for(int i=0;i<Count;i++)
        {
            current[i].impactLimit=Shotgun.Limit/Count;
            var r=current[i];
            ContactEnergy=Math.Max(ContactEnergy,r.ContactEnergy);
            if(r.Explodes(GunCard.Contact) || r.Explodes(GunCard.Immediate)) DangerRadius=Math.Max(DangerRadius,r.radius);
        }
    }
    // Делим уже модифицированную основу. Предел общий с артефактами.
    // Дозы, сила разрушения и импульс сохраняются на весь патрон.
    void Scatter()
    {
        int n=Math.Min(Shotgun.Pellets,limit/Count);
        for(int i=Count-1;i>=0;i--)
        {
            var r=current[i];
            float radius=r.radius;
            Divide(ref r,n);
            r.radius=Math.Min(radius,.75f);
            r.damage*=Shotgun.BuckshotImpact;
            for(int j=0;j<n;j++) current[i*n+j]=r;
        }
        Count*=n;
    }

    void Run(ArtifactRack rack,int side,GunNode node,int skip=-1)
    {
        if(rack==null || side>=2) return;
        for(int s=0;s<ArtifactRack.Slots;s++)
        {
            if(s==skip) continue;
            int id=rack.At(node,side,s);
            if(id<0) continue;
            for(int j=0;j<rack.items[id].Count;j++) Apply(rack.Step(id,j));
        }
    }

    internal void Trail(BarrelBlock type)
    {
        previous=new GunStep(GunOp.Trail,-(int)type);
        for(int i=0;i<Count;i++) AddTrail(ref current[i],type);
    }
    void AddTrail(ref GunRound r,BarrelBlock type,bool side=false,float dose=1)
    {
        r.trail=type;
        if(!capture) return;
        // Ветви могут ссылаться на один неизменяемый массив до первой записи.
        Array.Resize(ref r.trails,(r.trails?.Length??0)+1);
        r.trails[r.trails.Length-1]=new TrailDose(type,dose,side);
    }
    static void Divide(ref GunRound r,int n)
    {
        // Доля заряда хранится в массе, как у снарядов графа.
        r.mass=r.Mass/n;
        r.damage/=n;
        r.radius/=n;
        r.power/=n;
        r.volume/=n;
        if(r.trails==null) return;
        var doses=new TrailDose[r.trails.Length];
        for(int i=0;i<doses.Length;i++)
            doses[i]=new TrailDose(r.trails[i].type,r.trails[i].amount/n,r.trails[i].side);
        r.trails=doses;
    }

    void Merge(ref GunRound r,GunRound incoming)
    {
        r.mass=r.Mass+incoming.Mass;
        r.damage+=incoming.damage;
        r.power+=incoming.power;
        r.radius=Math.Min(16,r.radius+incoming.radius);
        r.volume=Math.Min(64,r.volume+incoming.volume);
        if(incoming.trail!=BarrelBlock.Empty) r.trail=incoming.trail;
        if(!capture || incoming.trails==null) return;
        // Не размножаем массивы следов при чередовании копий и слияний.
        int n=r.trails?.Length??0;
        var doses=new TrailDose[n+incoming.trails.Length];
        if(n>0) Array.Copy(r.trails,doses,n);
        foreach(var t in incoming.trails)
        {
            int k=0;
            while(k<n && (doses[k].type!=t.type || doses[k].side!=t.side)) k++;
            if(k==n) doses[n++]=t;
            else doses[k]=new TrailDose(t.type,doses[k].amount+t.amount,t.side);
        }
        Array.Resize(ref doses,n);
        r.trails=doses;
    }

    internal int limit=Shotgun.Limit;
    internal void Apply(GunStep step,bool secondPass=false)
    {
        // Повторы читают последнюю операцию, не рекурсивно вызывают друг друга.
        if(step.op==GunOp.Alternate) {alternate=!alternate;return;}
        if(step.op==GunOp.RandomSubset) {subset=true;return;}
        if(step.op==GunOp.Amplify) {amplify=true;return;}
        if(step.op==GunOp.OnImpact) {defer=true;return;}
        if(step.op==GunOp.Repeat)
        {
            if(!previous.HasValue) return;
            step=previous.Value;
        }
        previous=step;
        bool twice=amplify;
        amplify=false;
        int written=0,merged=-1;
        seed=CellRules.RuleBook.Mix(seed+1);
        int chosen=(int)(seed%(uint)Count);
        float v=step.value;
        for(int i=0;i<Count;i++)
        {
            var r=current[i];
            int copies=1;
            bool selected=secondPass ? amplified[i] : (!alternate || (i&1)==1) && (!subset || i==chosen ||
                (Count>2 && i!=(chosen+1)%Count && (CellRules.RuleBook.Mix(seed+(uint)i)&1)!=0));
            if(selected && defer)
            {
                if(r.Carrier && capture)
                {
                    Array.Resize(ref r.onImpact,(r.onImpact?.Length??0)+1);
                    r.onImpact[^1]=step;
                }
            }
            else if(selected)
            {
                switch(step.op)
                {
                    case GunOp.Merge:
                        if(merged<0) merged=written;
                        else { Merge(ref next[merged],r);continue; }
                        break;
                    case GunOp.Split:
                    case GunOp.Multiply:
                        // Сохраняем хотя бы одну ветвь на оставшийся вход.
                        copies=Math.Min((int)v,limit-written-(Count-i-1));
                        if(step.op==GunOp.Split) Divide(ref r,copies);
                        break;
                    case GunOp.Trail: AddTrail(ref r,(BarrelBlock)(-(int)v)); break;
                    case GunOp.SideTrail: AddTrail(ref r,(BarrelBlock)(-(int)v),true);break;
                    case GunOp.Seek: r.seek=(byte)v;break;
                    case GunOp.Mirror: r.mirror=!r.mirror;r.rotation=-r.rotation;break;
                    case GunOp.Rotate: r.rotation+=MathF.PI/4;break;
                    case GunOp.Ring: r.ring=true;break;
                    case GunOp.Sequence: r.delay+=i*.055f;break;
                    case GunOp.Jitter: r.delay+=.35f*CellRules.RuleBook.Roll(CellRules.RuleBook.Mix(seed+(uint)i));break;
                    case GunOp.Spiral: r.spiral=true;break;
                    case GunOp.Return: r.returning=true;break;
                    case GunOp.Bounce: r.bounces++;break;
                    case GunOp.Pierce: r.pierces++;break;
                    case GunOp.Wave: r.sine=true; break;
                    case GunOp.Guide: r.guided=true; break;
                    case GunOp.Fan: r.fan=1.8f; break;
                    case GunOp.Converge: r.fan=0; break;
                    case GunOp.Immediate: if(r.Carrier) r.trigger=GunCard.Immediate;break;
                    case GunOp.Remote: if(r.Carrier) r.trigger=GunCard.Remote;break;
                    case GunOp.Contact:
                    case GunOp.Timer:
                        if(r.Carrier)
                            r.trigger=step.op==GunOp.Timer ? GunCard.Timer : GunCard.Contact;
                        break;
                    case GunOp.Mass: r.mass=r.Mass*v;r.power*=v;r.gravity*=v;break;
                    case GunOp.Strength: r.toughness*=v;break;
                    case GunOp.Elasticity: r.elasticity*=v;break;
                    case GunOp.Stability: r.spread/=v;break;
                    case GunOp.Coating: r.coating*=v;break;
                    case GunOp.Rate: r.rate*=v;break;
                    case GunOp.Duration: r.duration*=v;break;
                    case GunOp.Speed: r.speed*=v; break;
                    case GunOp.Power: r.power*=v; break;
                    case GunOp.Damage: r.damage*=v;r.tissueMultiplier*=v; break;
                    case GunOp.Volume: r.volume*=v; break;
                    case GunOp.Radius: r.radius*=v; break;
                    case GunOp.Gravity: r.gravity*=v; break;
                    case GunOp.Size: r.size*=v; break;
                    case GunOp.Impulse: r.impulse*=v; break;
                    default: throw new ArgumentOutOfRangeException();
                }
            }
            for(int j=0;j<copies;j++)
            {
                if(twice) amplified[written]=selected;
                next[written++]=r;
            }
        }
        (current,next)=(next,current);
        Count=written;
        // Второй проход получает ровно потомков выбранных входов, в том числе при отсрочке.
        if(twice) Apply(step,true);
        alternate=subset=defer=false;
    }
}
