using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal static bool AimLow(Creature c,PlayerController foe,float cell,out Vector3? point)
    {
        var b=c.body;
        Vector3 forward=Flat(foe.pos-b.pos).normalized;
        var target=foe.pos+Vector3.up*(foe.height*.65f)-forward*(foe.radius*.35f);
        float unit=b.Actor?b.Actor.ModelUnit:c.anatomy.scale*cell;
        Vector3 local=new(0,target.y-b.pos.y,Flat(target-b.pos).magnitude);
        int previous=c.motor.attacker;
        point=null;
        float tolerance=foe.radius*.65f+(c.tool==null?0:c.Gear.reach);
        float extra=(foe.pos-b.pos).magnitude-(Reach(c)-c.extraReach);
        if(!c.effects.Aim(c.motor,local/unit,tolerance/unit,extra-.001f))return false;
        if(previous!=c.motor.attacker)c.UpdateStrike();
        point=target;
        return true;
    }

    static void RestoreAttack(Creature c)
    {
        if(c.effects==null || c.motor==null)return;
        int previous=c.motor.attacker;
        c.effects.DefaultStrike(c.motor);
        if(previous!=c.motor.attacker)c.UpdateStrike();
    }

    void Behave(Creature c,float dt)
    {
        c.cooldown-=dt;c.routeDelay-=dt;
        var body=c.body;
        if(!body.Striking && c.effects?.AlternateStrike==true)RestoreAttack(c);
        c.inCover=false;
        c.wounds.remaining=Mathf.Max(0,c.wounds.remaining-dt);
        if(c.anchor.Active && (c.stagger>0 || c.tactics.action is Intent.EscapeMaterial or Intent.Extinguish))
            c.Unroot();
        if(c.stagger>0)
        {
            c.jumpAxis=default;
            c.cut=default;
            c.stagger=Mathf.Max(0,c.stagger-dt);
            body.Step(dt,0,vs,0,0,false);
            return;
        }
        if(c.tactics.action is Intent.EscapeMaterial or Intent.Extinguish)
        {
            AvoidMaterial(c,dt);
            return;
        }
        var state=new Situation(c);
        var task=SelectTask(c,state,dt);
        var foe=state.contact?c.target:null;
        var delta=foe==null?Vector3.zero:foe.pos-c.position;
        float range=foe==null ? float.PositiveInfinity : delta.magnitude;
        c.callTimer-=dt;
        if(c.visible && c.decision.delay<=0 && !c.morale.fleeing)
        {
            if(c.callTimer<=0)
            {
                c.callTime+=dt;
                if(c.callTime>=(c.company>0?.85f:0)) { Signal(c); c.callTimer=c.profile.CallPeriod; c.callTime=0; }
            }
        }
        else c.callTime=0;
        if(!c.life.UsesTissue && c.memory<=0)c.life.Heal(Recovery(c)*dt);
        ref var tactics=ref c.tactics;
        bool acting=tactics.action!=Intent.Idle;
        var goal=acting?tactics.point:Destination(c,dt,task);
        c.anger-=dt;
        if(c.profile.CanDive && (c.life.tissue==null || c.life.tissue.Flying))
        {
            FlyCrow(c,goal,Mathf.Min(.05f,dt));
            return;
        }
        float reach=Reach(c);
        bool low=foe!=null && c.cooldown<=0 && !body.Striking && c.charge<=0 && c.rifle==null &&
            c.motor?.strikePlan.id>0 && foe.pos.y+foe.height<body.Bounds.center.y;
        float approach=low?reach+Mathf.Max(0,c.effects.freeReach-c.extraReach):reach;
        bool close=foe!=null && !foe.life.Dead && range<=approach && c.visible &&
            Clear(body.Bounds.center,foe.Bounds.center);
        if(!c.CanStrike)close=false;
        // Начатый удар завершается, даже если на этом шаге изменилась роль.
        bool cornered=c.morale.fleeing && c.morale.blocked && c.visible;
        if(!body.Striking && !cornered && (tactics.reserve || tactics.Withdrawing)) close=false;
        if(c.profile.CanShoot)
        {
            long time=PerfStats.Now();
            TickRifle(c,dt);
            PerfStats.crowd.shoot+=PerfStats.Now()-time;
        }
        if((c.anchor.Active || c.effects?.CanAnchor==true) && AnchorAction(c,foe,range,dt))return;
        if(c.jumpAxis!=default)
        {
            JumpStep(c,dt);
            return;
        }
        // Контакт уже подтверждён глазами. Первый ответ требует времени.
        // Не прерываем удар, срочный отход, заряжание или проход через преграду.
        if(c.visible && c.decision.delay>0 && c.decision.followMark<=0 && !acting && !body.Striking &&
            c.rifle?.rounds!=0 && c.passage.action==Intent.Idle)
        {
            c.intent=Intent.Assess;
            c.goal=c.position;
            // Первое наблюдение и заметность в луче отсчитываются одновременно.
            if(heroSight.range>0 && c.target==hero)
                c.decision.exposure=InSightSector(body)?c.decision.exposure+dt:0;
            CancelAim(c);
            body.Face(c.facing,dt,430);
            var wait=Vector3.zero;
            AnimalMotion(c,ref wait,dt);
            return;
        }
        if(!body.Striking) c.cut=default;
        // У тарана уже есть видимый разбег. Удар в упор требует замаха.
        bool ram=c.charge>0 && !body.Striking;
        Vector3? aim=body.Striking?body.StrikePoint:null;
        if(close && low)
        {
            close=AimLow(c,foe,vs,out aim);
            reach=Reach(c);
            close&=range<=reach;
        }
        if(close && c.tool!=null)close=CanReach(c,foe,aim);
        if(close && aim.HasValue)close=body.StrikePath(aim.Value,vs);
        bool ready=!close || body.Striking || c.motor==null || !body.Actor || body.Actor.CanReleaseSupport(c.motor);
        bool hit=ram ? close && c.cooldown<=0 : body.Strike(dt,foe,close && ready,ref c.cooldown,c.attackDelay,
            Windup(c),StrikeDot(c),attacker:c.motor?.attacker??0,aim:aim);
        if(hit && !ram && body.StrikePoint is Vector3 point)
        {
            float margin=vs*.5f+(c.tool==null?0:c.Gear.reach);
            hit=body.Actor && body.Actor.StrikeTouches(point,foe.Bounds,margin) &&
                Clear(point,foe.Bounds.ClosestPoint(point));
        }
        if(!ram && body.ContactFrame && !hit) HitLandscape(c);
        else if(hit && c.Weapon==ToolKind.Scythe) HitLandscape(c);
        // Пока кулаки восстанавливаются, пересечение границы досягаемости
        // не начинает удар. Дистанцию регулируем плавно, не меняя манёвр.
        bool recovering=c.Person && c.rifle==null && c.tool==null && !body.Striking && c.cooldown>0;
        bool stop=close && !recovering || body.Striking;
        if(stop)
        {
            c.intent=c.cut.action==Intent.Chop?Intent.Chop:Intent.Strike;
            CancelAim(c);
        }
        else
        {
            // В тупике используем только оружие в руках. Проверки видимости,
            // ствола, товарищей и готовности выстрела остаются в Armed.
            bool returnFire=cornered && tactics.action==Intent.Flee && range>reach && c.rifle!=null && c.CanGrip;
            if(c.profile.CanShoot && task!=Purpose.Protect && (!acting || c.rifle!=null) &&
                (!c.morale.fleeing || returnFire)) Armed(c,range,ref goal);
            if(acting)
            {
                c.intent=tactics.action;
                goal=tactics.point;
                if(c.intent==Intent.Hide) c.inCover=true;
                if(c.intent==Intent.Ambush && Flat(goal-c.position).sqrMagnitude<.16f)
                {
                    goal=c.position;
                    c.inCover=true;
                    if((tactics.breath-=dt)<=0)
                    {
                        world.sound?.Ambush(c);
                        tactics.breath=1.6f+.17f*(c.id%6);
                    }
                }
            }
            else if(task==Purpose.Fight && c.rifle==null && c.intent!=Intent.Fetch)
            {
                if(tactics.spacing==Intent.Idle) Intercept(c,range,ref goal);
                else
                {
                    c.intent=tactics.spacing;
                    if(Flat(tactics.point-c.position).sqrMagnitude<.09f) tactics.holding=true;
                    goal=tactics.holding ? c.position : tactics.point;
                }
            }
        }
        if(hit)
        {
            c.morale.fear=Mathf.Max(0,c.morale.fear-5);
            if(ram)
            {
                c.cooldown=c.attackDelay;
                if(c.effects?.ram==true)c.charge=0;
            }
            HitOpponent(c,foe,dt);
            if(!ram && !acting && !tactics.rush && (c.kind is Species.Dog or Species.Wolf or Species.Fox or Species.Cat ||
                c.Weapon==ToolKind.Knife && c.resident?.temper!="Безрассудный") && Backstep(c,1.8f,out var back))
                SetAction(c,Intent.SpringBack,back,.65f);
        }
        if(!ram && body.ContactFrame && c.Weapon==ToolKind.Scythe)
            foreach(var other in opponents)
                if(other!=foe && !other.life.Dead && CanReach(c,other) &&
                    Vector3.Dot(Flat(other.pos-c.position).normalized,body.StrikeHeading)>=StrikeDot(c))
                    HitOpponent(c,other,dt);
        if(!body.Striking && !ram && aim.HasValue)RestoreAttack(c);
        body.walkSpeed=WalkSpeed(c);
        if(c.inCover)
        {
            c.drive=default;
            var direction=Flat(c.lastSeen-c.position).normalized;
            if(c.intent==Intent.Ambush) direction+=tactics.edge*.85f;
            c.facing=direction.normalized;
            body.Face(c.facing,dt,430);
        }
        var dir=Steer(c,goal,dt,stop);
        if(c.jumpAxis!=default) { JumpStep(c,dt);return; }
        if(recovering && c.visible && c.intent==Intent.Pursue)
            dir*=Mathf.Clamp01((range-reach+.05f)/.35f);
        EvadeSight(c,dt,range,reach,ref dir);
        AnimalMotion(c,ref dir,dt);
    }
}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal float anger,callTimer,callTime;
        internal int shots;
        internal bool furious;
        internal FallenBody fallen;
        internal double fellAt;
    }

    void Death(Creature c,PlayerController distantBody=null)
    {
        c.fellAt=dangerTime;
        c.Unroot();
        c.Mark("Смерть · "+c.life.Last.source);
        debug?.Log(c,"Гибель • "+c.life.Last.source);
        bool local=distantBody==null;
        if(local)
        {
            world?.sound?.Call(c,true,true);
            if(c.life.tissue?.pendingVisual==true)woundMeshes.Schedule(c.life.tissue,show:true);
        }
        // Сохраняем ту же позу падения для последующей загрузки колонки.
        // За окном нет сетки для выброса жидкости, взрыва и осколков.
        c.fallen=new FallenBody(distantBody??c.body,vs,local?shooter?.Shots:null);
        if(!c.retired && !c.excluded && c.life.Dead) AwardShard(c.id);
        Loot(c);
        DropTool(c,rebuild:local);
        if(local)
        {
            Emit(c,0,true);
            bool charge=c.effects?.explosive>0 && c.anatomy!=null && c.anatomy.nodes[c.effects.explosive].fill>=1;
            if((charge || !c.HasGrowth && c.Level(Mutation.Detonation)>0) && shooter!=null)
            {
                world?.sound?.Blast(c.body.Bounds.center,4);
                shooter.Ram(c.body.Bounds.center/vs,48);
            }
        }
        if(c.rifle!=null)
        {
            c.rifle.position=c.position;
            c.rifle.reload=0;
            c.rifle.holder=0;
            c.rifle=null;
        }
        if(!local)return;
        var danger=Danger(c.position,Threat.Fight);
        foreach(var witness in active)
        {
            var delta=c.position-witness.position;
            if(!witness.Alive || delta.sqrMagnitude>24*24 ||
                delta.sqrMagnitude>CreatureProfile.NearSight*CreatureProfile.NearSight &&
                Vector3.Dot(witness.facing,Flat(delta).normalized)<CreatureProfile.SightDot-(witness.effects?.visionArc??0) ||
                !Clear(witness.body.Bounds.center,c.position+Vector3.up*vs)) continue;
            bool family=CloseTo(witness,c);
            if(c.Person && witness.resident!=null || !witness.Person && SameGroup(witness,c))
            {
                RememberDanger(witness,danger);
                Scare(witness,family || witness.owner==c.root?40:SameGroup(witness,c)?25:12,c.position);
            }
            if(!family && witness.owner!=c.root &&
                !(witness.pack!=0 && witness.pack==c.pack)) continue;
            witness.furious=!all.Exists(a=>a.root==c.root && a.Alive);
            witness.anger=witness.furious ? 20 : 5;
            if(!witness.visible && !witness.morale.fleeing) Alert(witness,c.position,30);
        }
    }

}

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal Vector3 rush;
        internal Vector3 drive;
        internal float charge;
        internal float nextLeap;
        internal bool CanCharge=>profile.CanCharge || effects?.ram==true;
        internal int friends;
    }

    static bool Young(Species kind) =>
        kind is Species.Chick or Species.Calf or Species.Piglet or Species.Kid or Species.Lamb;

    internal sealed partial class Creature
    {
        internal long heard;
        internal double heardAt;
        internal int caller;
        internal Vector3 callOrigin;
        internal string callReason;
    }

    long signalID;
    readonly System.Collections.Generic.HashSet<int> nearbyRoots=new();

    void CountCompany(Creature c)
    {
        nearbyRoots.Clear();
        foreach(var a in Near(c.position,8))
            if(a.root!=c.root && a.Alive && !a.morale.fleeing && c.company==a.company &&
                (a.position-c.position).sqrMagnitude<64) nearbyRoots.Add(a.root);
        c.friends=nearbyRoots.Count;
    }

    Tie Opinion(Creature a,Creature b)=>a.resident!=null && b.resident!=null &&
        ties.TryGetValue((a.root,b.root),out var t)?t:null;

    bool CloseTo(Creature a,Creature b)
    {
        if(a.spouse!=0 && a.spouse==b.root) return true;
        var link=Opinion(a,b);
        return link!=null && (link.reasons.Contains("Родня") || link.attachment>=75 && link.trust>=60);
    }

    void Signal(Creature c)
    {
        world?.sound?.Call(c,true);
        if(c.kind is Species.Cock or Species.Crow or Species.Dog) Noise(c.position,26,c.id);
        long id=++signalID;
        debug?.Log(c,$"Увидел цель • окрик {id}");
        foreach(var a in all)
        {
            if(c==a || !a.Alive || a.returnCycle!=0 || a.visible || a.morale.fleeing || a.heard==id) continue;
            float sq=(a.position-c.position).sqrMagnitude;
            float voice=(c.effects?.call??1)*(a.effects?.hearing??1);
            if(sq>65*65*voice*voice) continue;
            var link=Opinion(a,c);
            bool family=CloseTo(a,c);
            bool mates=c.company!=0 && c.company==a.company;
            bool related=a.owner==c.root || c.owner==a.root || c.pack!=0 && a.pack==c.pack;
            bool trusted=link!=null && link.trust>=55 && link.help>=35;
            bool nearby=(c.Person || c.kind==Species.Dog) && (a.Person || a.kind==Species.Dog);
            float radius=family || mates?65:related || trusted?38:nearby?18:0;
            if(link!=null && link.trust<25 && !family) radius=8;
            radius*=voice;
            // Resonators carry through walls. Allies hear the caller's position,
            // never the position of an unseen player.
            if(c.effects?.choir>0 && a.memory<=0)
            {
                float audible=Mathf.Min(40,20*c.effects.choir)*(a.effects?.hearing??1);
                if(sq<=audible*audible)
                {
                    a.heard=id;a.heardAt=clock?.elapsed??0;a.caller=c.id;
                    a.callOrigin=c.position;a.callReason="Хор рёбер";
                    Alert(a,c.position,Mathf.Max(8,Mathf.Sqrt(sq)/Mathf.Max(1,a.speed)+2));
                    continue;
                }
            }
            if(radius==0 || sq>radius*radius) continue;
            if(a.owner==c.root && active.Exists(other=>other.root==c.root && other.visible &&
                other.Alive && (other.position-a.position).sqrMagnitude<sq)) continue;
            if(!Clear(Eyes(c.body),a.body!=null?Eyes(a.body):a.position+Vector3.up*vs*6) && sq>36) continue;
            if(a.memory>0 && !family && a.memory>6) continue;
            a.heard=id;a.heardAt=clock?.elapsed??0;a.caller=c.id;a.callOrigin=c.position;
            a.callReason=family?"Близкий":mates?"Компания":trusted?"Доверие":related?"Стая или хозяин":"Рядом";
            // Слышна позиция зовущего. Координаты противника нужно получить самостоятельно.
            Alert(a,c.position,family?18:mates || related || trusted?12:6);
            debug?.Log(a,$"Окрик {id} от #{c.id} • {a.callReason} • поиск у {a.callOrigin}");
        }
    }


    void AnimalMotion(Creature c,ref Vector3 dir,float dt)
    {
        var b=c.body;
        if(Tethered(c,out var post))
        {
            var rope=Flat(c.position-post);
            if(rope.magnitude>vs*17 && Vector3.Dot(dir,rope)>=0)
                dir=-rope.normalized;
        }
        if(c.LegPace<=0)
        {
            c.drive=default;b.Step(dt,0,vs,0,0,false);return;
        }
        if(c.CanCharge && c.tactics.action is not (Intent.EscapeMaterial or Intent.Extinguish))
        {
            c.charge-=dt;
            if(!c.morale.fleeing && !(c.life.tissue?.reaction.legs>.55f) &&
                (c.profile.CanCharge || c.rifle==null && c.LegPace>=.53f && b.Grounded && c.intent is Intent.Pursue or Intent.Intercept) &&
                c.charge<=-CreatureProfile.ChargeRecovery && c.visible && !b.Striking && (c.lastSeen-b.pos).magnitude>CreatureProfile.ChargeRange)
            {
                c.charge=CreatureProfile.ChargeDuration;
                c.rush=Vector3.ProjectOnPlane(c.lastSeen-b.pos,Vector3.up).normalized;
            }
            if(c.charge>0)
            {
                b.walkSpeed=ChargeSpeed(b.walkSpeed,c.charge);
                dir=c.rush;
                if(!b.Fits(b.pos+dir*vs,vs))
                {
                    world?.sound?.Hit(b.Bounds.center+dir*(b.radius+vs),false);
                    shooter?.Ram((b.Bounds.center+dir*(b.radius+vs))/vs,c.force);
                    c.charge=0;
                    if(c.effects?.ram==true)c.stagger=.6f;
                }
            }
        }
        // Развести преследователей, не сдвигая их через коллизии мира.
        if(c.charge<=0 && !c.AtTable)
        {
            Vector3 offset=default;
            void Avoid(PlayerController other)
            {
                var d=b.pos-other.pos;
                if(d.y>=other.height || -d.y>=b.height) return;
                d.y=0;
                float min=b.radius+other.radius+(other==hero?.18f:.34f);
                if(d.sqrMagnitude>=min*min) return;
                if(d.sqrMagnitude<.0001f) d=c.id%2==0?Vector3.right*.01f:Vector3.left*.01f;
                offset+=d.normalized*Mathf.Clamp01((min-d.magnitude)/Mathf.Max(.12f,b.radius*.5f));
            }
            foreach(var opponent in opponents) if(!opponent.life.Dead) Avoid(opponent);
            foreach(var neighbour in Near(b.pos,b.radius+neighbors.widest+.34f))
                if(neighbour!=c && neighbour.Alive) Avoid(neighbour.body);
            dir=Vector3.ClampMagnitude(dir+offset*1.6f,1);
        }
        if(!c.visible && dir.sqrMagnitude>.01f) c.facing=dir.normalized;
        if(c.charge<=0)
        {
            if(c.resident!=null)dir=ResidentMotion(c,dir,b.walkSpeed,Mathf.Min(.05f,dt));
            else if(c.inertia<1)
            {
                float speed=b.walkSpeed;
                var wish=b.WindingUp || Flat(c.life.impulse).sqrMagnitude>4?Vector3.zero:dir*speed;
                float rate=wish.sqrMagnitude>c.drive.sqrMagnitude?18:24;
                c.drive=Vector3.MoveTowards(c.drive,wish,rate*c.inertia*Mathf.Min(.05f,dt));
                dir=speed>0?c.drive/speed:Vector3.zero;
            }
        }
        var face=Vector3.zero;
        if(c.Person && c.visible && !c.inCover && !b.Striking &&
            (c.intent is Intent.Hold or Intent.KeepRange or Intent.EvadeSight or Intent.Reload or
                Intent.Reposition or Intent.Cover or Intent.Guard or Intent.SpringBack ||
             c.morale.fleeing && c.morale.blocked ||
             c.intent is (Intent.Pursue or Intent.Intercept or Intent.Flank) &&
                Flat(c.lastSeen-c.position).sqrMagnitude<36))
        {
            // Достраиваем направление между проверками зрения только по
            // последнему наблюдению. Это не меняет точку атаки и маршрут.
            var lead=Vector3.ClampMagnitude(c.observedSpeed*Mathf.Min(.1f,c.sampleAge),.45f);
            face=Flat(c.lastSeen+lead-c.position);
        }
        bool leap=c.effects?.spring>=1 && TryLeap(c,dir,dt);
        b.Step(dt,0,vs,dir.x,dir.z,leap,crouch:c.Person && c.inCover,combatFacing:face);
    }

    // A visible running start commits to the last observed direction. The
    // controller still owns gravity, head clearance, contact and landing.
    bool TryLeap(Creature c,Vector3 dir,float dt)
    {
        var b=c.body;
        c.nextLeap-=dt;
        if(c.nextLeap>0 || !b.Grounded || !c.visible || c.rifle!=null || c.charge>0 ||
            c.intent is not (Intent.Pursue or Intent.Intercept) || c.morale.fleeing ||
            b.Striking || b.Crouching || c.inCover || c.life.surface.Jump<.8f || c.LegPace<.53f)return false;
        var to=Flat(c.lastSeen-b.pos);
        float gap=to.magnitude-Reach(c);
        // Толчковая нога не может одновременно оттолкнуться и вытянуться
        // для удара. Разбег оцениваем без её вылета, импульс — до цели удара.
        bool springStrike=c.motor?.attackSupport>0 && c.anatomy.nodes[c.motor.attackSupport].program=="VaultLegs";
        float approach=gap+(springStrike?c.extraReach:0);
        if(gap<=0 || approach<1.6f || gap>4.5f || Vector3.Dot(dir,to.normalized)<.8f)return false;
        c.nextLeap=3;
        if(!b.Fits(b.pos+Vector3.up*vs,vs))return false;
        c.life.AddImpulse(to.normalized*Mathf.Min(6,gap*1.6f));
        return true;
    }

    internal static Vector3 ResidentMotion(Creature c,Vector3 wish,float speed,float dt)
    {
        var data=c.resident.settings;
        // Пока сильный толчок несёт жителя, он не бежит сквозь него.
        // Сам импульс гасится физикой тела. Затем разгоняемся с места.
        if(speed<=0 || Flat(c.life.impulse).sqrMagnitude>4)return c.drive=Vector3.zero;
        if(c.body?.WindingUp==true)
        {
            if(c.inertia>=1)return c.drive=Vector3.zero;
            wish=Vector3.zero;
        }
        float current=c.drive.magnitude,target=wish.magnitude*speed;
        Vector3 heading=current>.001f?c.drive/current:wish.normalized;
        if(target>.001f)
            heading=Vector3.RotateTowards(heading,wish.normalized,
                Handling(c,Stat.Turn,data.turnDegrees)*Mathf.Deg2Rad*dt,0);
        // На крутом повороте сбрасываем ход. Иначе радиус поворота на бегу
        // больше расстояния до узла пути и человек нарезает круги у дверей.
        if(target>.001f) target*=Mathf.Clamp01(Vector3.Dot(heading,wish.normalized));
        var rates=target>current?data.acceleration:data.braking;
        c.drive=heading*Mathf.MoveTowards(current,target,Handling(c,target>current?Stat.Acceleration:Stat.Braking,rates)*dt);
        return c.drive/speed;
    }
}
