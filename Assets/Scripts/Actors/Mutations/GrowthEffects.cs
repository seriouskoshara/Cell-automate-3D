using UnityEngine;
using K=GrowthKind;

// Effects belong to their surviving branch. The separate list of relics describes
// loot rights; losing a part never manufactures a new relic or removes an old one.
internal sealed partial class GrowthEffects
{
    internal float power=1,pace=1,senses=1,air=1,healing,period=1,reach;
    internal float tissueMass=1,volumeScale=1;
    internal float mass=>tissueMass*volumeScale;
    internal float mobility=1;
    internal float Speed=>pace*mobility;
    internal int attacker,gland,explosive;
    internal int groundNode,wallNode;
    internal bool CanAnchor=>groundNode!=0 || wallNode!=0;
    internal readonly System.Collections.Generic.List<int> glands=new();
    internal bool hasWeapon,hasGland,handStrike;
    // Снимок одной ветви. При смене цели вместе с позой меняются только
    // сила, период и эффекты той части, которой действительно нанесён удар.
    struct Strike
    {
        internal int id,support;
        internal bool hand;
        internal float score,power,reach,period,stun,venom,drain,pull;
    }
    System.Collections.Generic.List<Strike> strikes;
    int primary;
    internal bool AlternateStrike=>strikes!=null && attacker!=strikes[primary].id;

    void Use(GrowthMotor motor,Strike strike)
    {
        motor.attacker=attacker=strike.id;
        motor.attackSupport=strike.support;
        motor.strikePlan=motor.Plan(attacker);
        handStrike=strike.hand;power=strike.power;reach=strike.reach;
        period=strike.period;stun=strike.stun;venom=strike.venom;drain=strike.drain;pull=strike.pull;
    }

    // Для подхода учитываем все свободные конечности. Опору можно
    // снять уже в ближнем бою, если свободные ветви не достают.
    internal float freeReach;
    internal void ExtendStrikes(GrowthBody body,float left,float right)
    {
        if(strikes==null)return;
        for(int i=0;i<strikes.Count;i++)
        {
            var st=strikes[i];
            if(left>0 && body.Linked(st.id,3))st.reach=Mathf.Max(st.reach,left);
            if(right>0 && body.Linked(st.id,4))st.reach=Mathf.Max(st.reach,right);
            if(st.support==0)freeReach=Mathf.Max(freeReach,st.reach);
            strikes[i]=st;
        }
        reach=strikes[primary].reach;
    }

    internal bool Aim(GrowthMotor motor,Vector3 target,float tolerance,float requiredExtra=0)
    {
        if(strikes==null)return false;
        int choice=-1;
        float best=float.NegativeInfinity;
        for(int i=0;i<strikes.Count;i++)
        {
            var strike=strikes[i];
            if(strike.reach<requiredExtra || !motor.Plan(strike.id).CanReach(target,tolerance))continue;
            float score=strike.score+(strike.support==0?4:0);
            if(score>best || score==best && strike.id==motor.hand){choice=i;best=score;}
        }
        if(choice<0)return false;
        Use(motor,strikes[choice]);
        return true;
    }

    internal void DefaultStrike(GrowthMotor motor)
    {
        if(strikes!=null)Use(motor,strikes[primary]);
    }

    internal static GrowthEffects Read(GrowthBody body,GrowthMotor motor,float cellSize,bool equipment,bool voxelDamage=false,
        TissueBody tissue=null)
    {
        // Giant меняет размер вокселя, оставляя прежнее число вокселей.
        // В обеих ветках масса тканей уже учитывает утраченные части.
        float size=body.SizeFactor;
        var fx=new GrowthEffects{tissueMass=Mathf.Max(.15f,tissue?.MassRatio(body)??body.MassRatio),
            volumeScale=size*size*size,
            senses=body.Vision,air=voxelDamage?1:body.Breath};
        // Вместе с телом увеличиваются и мышцы. Подвижность ограничивает
        // лишняя нагрузка относительно здорового тела того же размера.
        fx.mobility=1/Mathf.Sqrt(Mathf.Max(1,fx.tissueMass));
        float active=0,drive=0,best=float.NegativeInfinity;
        motor.attacker=motor.attackSupport=0;
        System.Span<float> strength=stackalloc float[body.next];
        System.Span<bool> intermediate=stackalloc bool[body.next];
        strength.Clear();intermediate.Clear();
        foreach(var layer in body.nodes.Values)
        {
            if(layer.force!=1 && layer.kind is K.Muscle or K.Tendon && body.Usable(layer.id))
                strength[layer.parent]+=(layer.force-1)*(1-layer.injury)*layer.control*(tissue?.Remaining(body,layer)??1);
            if(layer.kind is K.Tentacle or K.Tongue && layer.Works &&
                body.nodes.TryGetValue(layer.parent,out var parent) && parent.program==layer.program)
                intermediate[layer.parent]=true;
        }
        foreach(var n in body.nodes.Values)
        {
            if(n.kind==K.Sac && IsEmitter(n.program))fx.hasGland=true;
            if(!body.Usable(n.id))continue;
            float quality=n.control*(1-n.injury);
            if(n.program is "GroundSpur" or "WallHook" or "Root" or "Mycelium" or "Sucker" &&
                quality>=.15f && tissue?.Linked(n.id)!=false)
            {
                if(n.program is "GroundSpur" or "Mycelium" || n.program=="Root" && n.foot)fx.groundNode=n.id;
                if(n.program is "WallHook" or "Mycelium" or "Sucker")fx.wallNode=n.id;
            }
            fx.Adapt(body,n);
            if(n.kind==K.Sac && IsEmitter(n.program))
            {
                if(n.program=="Blast")fx.explosive=n.id;
                else{fx.gland=n.id;fx.glands.Add(n.id);}
            }
            if(!intermediate[n.id] && CanAttackWith(body,n))
                fx.ConsiderStrike(body,motor,n,tissue,equipment,strength,cellSize,ref best);
            if(motor.planted.Contains(n.id))
            {
                // Мышцы передают усилие через каждую выбранную цепь один раз.
                var link=n;
                float effort=0,support=quality;
                while(link.id!=(body.human?14:AnimalModel.Body))
                {
                    support=Mathf.Min(support,link.control*(1-link.injury));
                    effort+=strength[link.id];
                    if(!body.nodes.TryGetValue(link.parent,out link))break;
                }
                active+=support;
                if(n.program=="VaultLegs"){fx.jump+=.45f*support;fx.spring+=support;}
                else if(n.program=="BoneStilts")fx.traction+=.23f*support;
                drive+=effort*support;
            }
            switch(n.kind)
            {
                case K.Hair:
                    if(n.program is "Touch" or "Antenna")fx.senses+=.05f*quality;
                    break;
                case K.Wing:if(n.program is "Wing" or "Wings")fx.pace+=.06f*quality;break;
                case K.Muscle:case K.Tendon:
                    quality*=tissue?.Remaining(body,n)??1;
                    if(n.program is "Fast" or "Strap" or "Tendon")
                    {
                        // Сокращения ускоряют действие именно той цепи,
                        // на которой выросла мышца. Парные стопы не дублируют бонус.
                        foreach(int foot in motor.planted)if(body.Linked(foot,n.parent))
                        {
                            fx.pace+=quality*.12f;
                            break;
                        }
                    }
                    if(n.program=="Fat")fx.pace-=.04f*(1-n.injury)*(tissue?.Remaining(body,n)??1);
                    break;
            }
            if(n.program is "Clot" or "Crust" or "Self")
                fx.healing+=.4f*quality;
            if(n.program is "Heart" or "Pulse" && n.id>=32)fx.healing+=.22f*quality;
            if(n.program is "Root" && n.foot)fx.pace-=.08f*quality;
            if(n.program is "Light" or "Jump")fx.pace+=.06f*quality;
            if(n.program=="Cramp")fx.period+=.22f;
            if(n.program is "Reflex" or "Loose")fx.period-=.08f*quality;
        }
        fx.Systems(body,voxelDamage);
        motor.attacker=fx.attacker;
        motor.strikePlan=motor.Plan(fx.attacker);
        fx.hasWeapon=fx.attacker!=0;
        float trunk=strength[body.human?14:AnimalModel.Body];
        // Четыре родные лапы не дают бонус при первой мутации животного.
        int usual=body.human || !body.nodes.ContainsKey(13)?2:4;
        float extra=Mathf.Max(0,active-usual);
        float push=drive/Mathf.Max(usual,motor.supports)+trunk*.25f;
        fx.pace=Mathf.Clamp(fx.pace+.52f*extra/(2+extra)+push,.3f,1.8f);
        fx.jump=Mathf.Min(1.85f,fx.jump+push)*fx.mobility;
        if(fx.strikes==null)Finish();
        else
        {
            float period=fx.period,stun=fx.stun,venom=fx.venom,drain=fx.drain,pull=fx.pull;
            for(int i=0;i<fx.strikes.Count;i++)
            {
                var st=fx.strikes[i];
                fx.attacker=st.id;fx.power=st.power;
                fx.period=period;fx.stun=stun;fx.venom=venom;fx.drain=drain;fx.pull=pull;
                Finish();
                st.power=fx.power;st.period=fx.period;st.stun=fx.stun;
                st.venom=fx.venom;st.drain=fx.drain;st.pull=fx.pull;
                fx.strikes[i]=st;
            }
            fx.DefaultStrike(motor);
        }
        return fx;

        void Finish()
        {
            fx.power=fx.hasWeapon?Mathf.Clamp(fx.power*(1+trunk*.5f),.08f,3):0;
            if(fx.hasWeapon)foreach(var layer in body.nodes.Values)
            {
                if(layer.program is "Fast" or "Strap" or "Tendon" && body.Usable(layer.id) && body.Linked(fx.attacker,layer.parent))
                    fx.period-=.12f*layer.control*(1-layer.injury)*(tissue?.Remaining(body,layer)??1);
                if(!equipment && layer.program!=null && body.Linked(fx.attacker,layer.id))
                    fx.AdaptStrike(body,layer);
            }
            fx.period=Mathf.Clamp(fx.period,.5f,2);
        }
    }

    internal static bool CanAttackWith(GrowthBody body,GrowthBody.Node n)=>
        n.hand || n.mouth || n.foot && n.program!="Root" || n.program=="Needles" ||
        n.kind is K.Jaw or K.Teeth or K.Spike or K.Tentacle or K.Tongue ||
        !body.human && n.id==AnimalModel.Head;

    // Choose a single chain for animation, damage, reach and cooldown. A
    // grounded limb can swing only if another contact can carry the body.
    void ConsiderStrike(GrowthBody body,GrowthMotor motor,GrowthBody.Node tip,TissueBody tissue,
        bool equipment,System.ReadOnlySpan<float> strength,float cellSize,ref float best)
    {
        if(equipment?tip.id!=motor.hand:motor.Reserved(body,tip.id))return;
        if(tissue!=null && !(tip.hand?tissue.CanHold(tip.id):tip.foot?tissue.CanStep(tip.id):tissue.Linked(tip.id,true)))return;
        int support=motor.SupportFor(body,tip.id);
        if(support!=0 && (motor.supports<=1 || equipment))return;

        float force=tip.foot?.8f:tip.kind is K.Spike or K.Teeth?1.22f:tip.program=="Needles"?1.12f:
            tip.mouth?Mathf.Max(.45f,.32f+tip.bounds.size.magnitude*.19f):1;
        float control=1;
        float length=Vector3.Distance(tip.bounds.center,tip.pivot);
        int trunk=body.human?14:AnimalModel.Body;
        var link=tip;
        bool usesHand=false;
        while(link.id!=trunk)
        {
            usesHand|=link.hand;
            control=Mathf.Min(control,link.control*(1-link.injury));
            force*=link.force*(1+strength[link.id]);
            if(link.parent==trunk || !body.nodes.TryGetValue(link.parent,out var parent))break;
            length+=Vector3.Distance(link.pivot,parent.pivot);
            link=parent;
        }
        if(control<.05f)return;
        force=Mathf.Clamp(force*control,0,3);
        // A normal arm or leg already strikes within the species' base reach.
        float allowance=tip.kind==K.Hand || tip.foot?4:0;
        float extra=tip.id<32?0:Mathf.Max(0,length-allowance)*control*body.scale*cellSize;
        var roles=motor.roles;
        float distance=tip.hand?length*control*body.scale*cellSize:extra;
        float score=force*(roles?.force??1)+Mathf.Min(distance,2)*.35f*(roles?.reach??1);
        if(support!=0)score-=1.5f*(roles?.reserve??1);
        if(tip.id==roles?.preferred)score+=16;
        if(motor.Plan(tip.id).id!=0)
            (strikes??=new()).Add(new Strike{id=tip.id,support=support,score=score,
                power=force,reach=extra,hand=usesHand});
        if(score<best || score==best && tip.id!=motor.hand)return;
        if(strikes!=null)primary=strikes.Count-1;
        best=score;
        attacker=tip.id;power=force;reach=extra;handStrike=usesHand;
        motor.attackSupport=support;
    }

    internal static bool IsEmitter(string name)=>name is "Acid" or "Oil" or "Gas" or "Water" or "Sand" or "Fire"
        or "SpitFan" or "PitchMaw" or "SmokeHood"
        or "Electric" or "Blast" or "Glue" or "Foam" or "Silk" or "Slime" or "Ray" or "Ink" or "Spore" or "Jet" or "Squid";
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal GrowthEffects effects;
        internal bool CanStrike=>anatomy!=null && motor!=null ?
            effects?.hasWeapon==true && motor.attacker==effects.attacker :
            life.tissue?.CanAttack??(!Person || effects==null || effects.hasWeapon);
        internal int GlobalLevel(Mutation trait)
        {
            int value=Level(trait);
            if(history.Count==0)return value;
            int first=traits.Count-history.Count;
            for(int i=0;i<history.Count;i++)
                if(first+i>=0 && traits[first+i]==trait && Local(history[i],trait))value--;
            return Mathf.Max(0,value);
        }
        static bool Local(GrowthEvent e,Mutation t)
        {
            if(e.failed)return true;
            if(t==Mutation.Vitality && e.Rule.kind is GrowthKind.Organ or GrowthKind.Sac)return true;
            if(t is Mutation.Heat or Mutation.Insulation or Mutation.BlastGuard or Mutation.ChemicalGuard)return true;
            if(t is Mutation.Weight or Mutation.Strength or Mutation.Armor or Mutation.Haste or Mutation.Reflex)
                return true;
            return t==Mutation.Breath && e.Rule.kind is GrowthKind.Organ or GrowthKind.Sac;
        }
        internal void RefreshEffects(float cellSize)
        {
            if(anatomy==null || motor==null)return;
            SyncToolGraft();
            motor.Equip(anatomy,life.tissue,tool!=null,rifle!=null);
            effects=GrowthEffects.Read(anatomy,motor,cellSize,tool!=null,life.UsesTissue,life.tissue);
            if(!CanCharge && charge>0)charge=0;
            RecalculateReach(cellSize);
            UpdateStrike();
            life.airFactor=effects.air;life.gills=effects.gills;
            life.swim=effects.swim;life.lift=effects.lift;life.jump=effects.jump;
            motor.learning=effects.learning;
            life.conceal=effects.conceal;
        }
        internal void UpdateStrike()
        {
            // Пересчёт от профиля, без накопления множителей при тренировке,
            // смене инструмента, повторном подключении и после ранения.
            new CreatureStats(this).ApplyMotion(this);
            extraReach=effects.reach;
        }
    }
}
