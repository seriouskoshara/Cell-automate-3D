using UnityEngine;

internal sealed partial class VillagePopulation
{
    internal sealed partial class Creature
    {
        internal float tacticTime, shotFlash, shelterTime;
        internal Vector3 shelterFrom;
        internal int strafeSide;
    }

    static (float spread,float reload,float distance,float lead) Training(Creature c) => c.skill switch
    {
        Skill.Hunter=>(1.5f,2.2f,30f,1f),
        Skill.Farmer=>(4f,2.8f,22f,.72f),
        Skill.Drunk=>(14f,5f,10f,.12f),
        _=>(7f,3.5f,16f,.45f)
    };

    const float ShotSpacing=.48f;
    float RifleRange(Creature c,System.Collections.Generic.List<StatStep> steps=null) =>
        StatValue.Start(Stat.Range,Training(c).distance,steps,StatSource.Skill,(int)c.skill)
            .Apply(StatSource.Cartridge,StatOp.AtMost,vs*Shooter.ResidentRound.range).value;

    static float ShotInterval(Creature c,float range,System.Collections.Generic.List<StatStep> steps=null)
    {
        var v=StatValue.Start(Stat.ShotInterval,ShotSpacing,steps);
        if(c.support && c.rifle.rounds==2 && range>4)
            v=v.Apply(StatSource.Cover,StatOp.Set,1.35f,condition:StatCondition.Supporting);
        return v.value;
    }

    static void CancelAim(Creature c)
    {
        c.body?.Aim(Vector3.zero);
    }

    void TickRifle(Creature c,float dt)
    {
        c.tacticTime-=dt;
        c.shotFlash-=dt;
        var gun=c.rifle;
        c.shelterTime=gun?.rounds==0 ? Mathf.Max(0,c.shelterTime-dt) : 0;
        if(gun==null) return;
        gun.position=c.position;
        if(gun.rounds>0) return;
        float duration = Training(c).reload;
        if(c.motor!=null)
        {
            if(c.motor.supportQuality<.42f || !c.motor.canFire)
            {
                c.motor.reason="Не хватает второй кисти для перезарядки";
                return;
            }
            duration*=1+.65f*(1-c.motor.supportQuality);
        }
        if(gun.reload<=0)
        {
            gun.reload=duration;
            world?.sound?.Reload(c.position,false,false);
        }
        float before=gun.reload;
        gun.reload-=dt*c.life.surface.Reload;
        float insert=duration*(1-Shotgun.InsertAt);
        if(before>insert && gun.reload<=insert && c.motor!=null &&
            (c.mount?.Ready!=true || !c.mount.FitGrowth(c.body.Visual.forward,true)))
        {
            gun.reload=before;
            return;
        }
        if(before>insert && gun.reload<=insert)
            world?.sound?.Play("Cartridge",SoundBus.Weapon,c.position,.51f,12);
        if(gun.reload<=0)
        {
            gun.rounds=2; gun.reload=0;
            c.shelterTime=0;
            c.tacticTime=0;
            c.decision.firePoint=null;
            world?.sound?.Reload(c.position,false,true);
        }
        c.mount?.SyncReload(1-gun.reload/duration);
    }

    bool FindRifle(Creature c,float range,ref Vector3 goal)
    {
        if(!c.CanGrip || c.ToolGrafted)return false;
        Rifle chosen=null;
        float best=c.memory>0 ? 18*18 : 8*8;
        foreach(var gun in rifles)
        {
            if(gun.holder!=0) continue;
            float d=(gun.position-c.position).sqrMagnitude;
            if(d>=best || (gun.lot!=c.lot && !Clear(Eyes(c.body),gun.position+Vector3.up*vs))) continue;
            best=d;chosen=gun;
        }
        if(chosen==null) return false;
        if(best>1.8f*1.8f || !Clear(c.body.Bounds.center,chosen.position+Vector3.up*vs))
        {
            if(range>3) { goal=chosen.position; c.intent=Intent.Fetch; }
            return false;
        }
        DropTool(c);
        c.Mark("Взято ружьё");
        chosen.holder=c.id;
        c.rifle=chosen;
        if(c.motor!=null)c.RefreshEffects(vs);
        c.tacticTime=0;
        c.decision.firePoint=null;
        Stats(c);
        if(c.refreshGrip)ChangeEquipment(c);
        c.mount?.SetVisible(true);
        return true;
    }

    static Vector3 Shoulder(PlayerController body) => body.pos+Vector3.up*(body.height*.65f);

    // Ствол и цель в метрах. Скорость и гравитация выстрела в клетках.
    Vector3 Lead(Creature c,Vector3 muzzle,out float flight)
    {
        var round=Shooter.ResidentRound;
        float speed=round.speed*vs;
        var v=c.observedSpeed*Training(c).lead;
        var point=c.aimPoint;
        for(int i=0;i<4;i++)
        {
            float t=(point-muzzle).magnitude/speed;
            point=c.aimPoint+v*t+Vector3.up*(round.gravity*vs*.5f*t*t);
        }
        flight=(point-muzzle).magnitude/speed;
        return point;
    }

    static Vector3 Scatter(Creature c,Vector3 direction,int seed)
    {
        var rng=new SimRandom((uint)seed);
        rng.Seed(c.id,c.shots+1);
        float angle=Spread(c);
        return Quaternion.LookRotation(direction)*Quaternion.Euler(
            (rng.Rf()*2-1)*angle,(rng.Rf()*2-1)*angle,0)*Vector3.forward;
    }

    bool FireLane(Creature c,Vector3 from,Vector3 to,float flight=0)
    {
        if(!Clear(from,to,true)) return false;
        Vector3 delta=to-from;
        var ray=new Ray(from,delta.normalized);
        float length=delta.magnitude;
        foreach(var a in active)
        {
            if(a==c || !a.Alive) continue;
            var bounds=a.body.Bounds;
            if(flight>0)
            {
                // Только перед спуском учитываем и место, куда товарищ уже
                // шагает. Сохраняем исходный объём и по 10 см запаса по бокам.
                var step=a.drive*Mathf.Min(.1f,flight);
                bounds.center+=step*.5f;
                bounds.Expand(new Vector3(Mathf.Abs(step.x)+.2f,0,Mathf.Abs(step.z)+.2f));
            }
            if(bounds.Contains(from) || bounds.IntersectRay(ray,out float d) && d<length) return false;
        }
        return true;
    }

    bool LineUp(Creature c,Vector3 start,Vector3 muzzle,out Vector3 point)
    {
        point=Lead(c,muzzle,out float time);
        var round=Shooter.ResidentRound;
        if(time<.001f || time>round.range/round.speed || !FireLane(c,start,muzzle)) return false;
        // Выбор позиции проверяет номинальную дугу. Разброс применяется только к реальной пуле.
        int parts=Mathf.Max(1,Mathf.CeilToInt(time*5));
        Vector3 prev=muzzle;
        for(int i=1;i<=parts;i++)
        {
            float f=(float)i/parts;
            Vector3 next=Vector3.Lerp(muzzle,point,f)-Vector3.up*(.5f*round.gravity*vs*time*time*f*f);
            if(!FireLane(c,prev,next,time*f)) return false;
            prev=next;
        }
        return true;
    }

    // После реакции на контакт можно стрелять на первом свободном такте,
    // в том числе во время манёвра или зова товарищей.
    void Armed(Creature c,float range,ref Vector3 goal)
    {
        if(c.motor!=null && !c.motor.canFire){CancelAim(c);return;}
        if(c.rifle==null && (FindTool(c,range,ref goal) || !FindRifle(c,range,ref goal))) return;
        if(c.rifle.rounds==0)
        {
            ReloadMove(c,ref goal);
            return;
        }
        if(!c.visible || shooter==null || c.decision.delay>0)
        {
            CancelAim(c);
            if(c.decision.followMark>0 && c.tacticTime>0 && c.decision.firePoint.HasValue)
                ContinueRifleStep(c,ref goal);
            return;
        }
        var start=Shoulder(c.body);
        var dir=(c.aimPoint-start).normalized;
        var muzzle=start+dir*(c.body.radius+vs);
        if(range>RifleRange(c) || c.target==hero && shooter.OffscreenAhead(c.body.Bounds.center))
        {
            CancelAim(c);
            if(!c.tactics.Withdrawing) RifleMove(c,range,false,false,ref goal);
            return;
        }
        c.body.Aim(dir);
        if(!c.support || range<=4) c.cooldown=Mathf.Min(c.cooldown,ShotSpacing);
        if(c.cooldown<=0)
        {
            bool obstructed=false;
            if(c.motor!=null && c.mount?.Ready!=true)return;
            if(c.mount?.Ready==true)
            {
                var aim=Lead(c,muzzle,out _)-muzzle;
                c.body.Aim(aim);
                // Нулевой шаг рига уточняет положение дула. Большой поворот
                // сначала выполняется обычным наведением в Animate.
                if(Vector3.Dot(c.body.Visual.forward,Flat(aim).normalized)<.985f)
                {
                    if(!c.tactics.Withdrawing) RifleMove(c,range,true,false,ref goal);
                    return;
                }
                c.body.PrepareRig(0,vs);
                c.body.Actor.ApplyForShot();
                if(c.motor!=null && !c.mount.FitGrowth(aim,false))return;
                muzzle=c.mount.Muzzle(2-c.rifle.rounds);
                obstructed=c.mount.Clearance(c.body,vs,2)<1;
                if(c.motor!=null && c.body.Actor.grown!=null)
                {
                    float test=Mathf.Min(range,3);
                    if(c.body.Actor.grown.Raycast(new Ray(muzzle,aim),ref test,out _))
                    {
                        obstructed=true;c.motor.reason="Ткань на линии выстрела";
                    }
                }
            }
            if(obstructed || !LineUp(c,start,muzzle,out var point))
            {
                if(!c.tactics.Withdrawing) RifleMove(c,range,true,true,ref goal);
                return;
            }
            Vector3 launch=Scatter(c,(point-muzzle).normalized,village.Seed);
            shooter.EnemyShot(c.id,start/vs,(muzzle-start)/vs,launch,point/vs);
            c.shots++;
            debug?.Log(c,"Выстрел • линия свободна");
            // Разброс патрона не поворачивает корпус стрелка.
            c.body.ShowShot(point-muzzle);
            Noise(c.position,42,c.id,Threat.Shot);
            c.shotFlash=.24f;
            // У прикрывающего остаётся патрон, пока сосед уходит заряжать.
            c.cooldown=ShotInterval(c,range);
            c.rifle.rounds--;
            if(c.rifle.rounds==0)
            {
                TickRifle(c,0);
                ReloadMove(c,ref goal);
                return;
            }
        }
        if(!c.tactics.Withdrawing) RifleMove(c,range,true,false,ref goal);
    }

    // Время шага отвечает за конкретную точку, оставшееся время решения —
    // за выбор следующего шага. Повтор того же манёвра не продлевает решение.
    static void BeginRifleStep(Creature c,Intent plan,Vector3? point,float time,ref Vector3 goal)
    {
        ref var d=ref c.decision;
        bool moving=plan is Intent.Strafe or Intent.Reposition;
        if(!moving || d.plan!=plan || d.remaining<=0)
        {
            d.remaining=moving ? Commitment(c) : time;
            d.wing=moving ? c.wing : 0;
        }
        d.plan=c.intent=plan;
        d.firePoint=point;
        c.tacticTime=time;
        c.routeDelay=0;
        goal=point ?? (plan==Intent.Pursue ? c.lastSeen : c.position);
    }

    static void ContinueRifleStep(Creature c,ref Vector3 goal)
    {
        ref var d=ref c.decision;
        if(d.firePoint.HasValue && Flat(d.firePoint.Value-c.position).sqrMagnitude<.12f)
            d.firePoint=null;
        c.intent=d.plan;
        goal=d.firePoint ?? (d.plan==Intent.Pursue ? c.lastSeen : c.position);
    }

    // Стрелять можно и во время шага. Краткое перекрытие ствола или выход
    // за границу экрана запрещает выстрел сразу, но не отменяет движение.
    void RifleMove(Creature c,float range,bool inRange,bool blocked,ref Vector3 goal)
    {
        ref var d=ref c.decision;
        // Уже заняли огневую позицию. Перед вторым выстрелом не срываемся
        // с места на один-два кадра до обязательной перезарядки.
        if(inRange && d.plan==Intent.Reposition && !d.firePoint.HasValue &&
            c.rifle.rounds==1 && c.cooldown>0 && c.cooldown<=.15f)
        {
            ContinueRifleStep(c,ref goal);
            return;
        }
        if(c.tacticTime>0 && d.plan is (Intent.Pursue or Intent.Strafe or Intent.Reposition))
        {
            ContinueRifleStep(c,ref goal);
            if(d.plan!=Intent.Strafe || d.firePoint.HasValue) return;
        }
        if(inRange)
        {
            // With heavy wet clothing, keep a clear firing position instead
            // of committing to another sidestep. A blocked muzzle still wins.
            if(!blocked && range>4 && c.life.tissue?.reaction.load>=.55f)
            {
                BeginRifleStep(c,Intent.Hold,null,.35f,ref goal);
                return;
            }
            // Пока держим боковой ход, сначала ищем продолжение с линией огня.
            // Дошли до цели — можно продолжить начатый ход. Если время
            // вышло до прибытия, повторять неудачный шаг в ущерб выстрелу нельзя.
            bool keepStride=d.plan==Intent.Strafe && d.remaining>0 && !d.firePoint.HasValue;
            if(blocked && !keepStride && FindPosition(c,false,ref goal)) return;
            if(Strafe(c,range,ref goal)) return;
            if(blocked && keepStride && FindPosition(c,false,ref goal)) return;
        }
        // Нет подходящей позиции. Идём к текущей отметке, повторяем поиск
        // через короткий интервал, даже если боец за это время сдвинулся.
        BeginRifleStep(c,Intent.Pursue,null,.45f,ref goal);
    }

    void ReloadMove(Creature c,ref Vector3 goal)
    {
        CancelAim(c);
        c.intent=Intent.Reload;
        if(c.tactics.Withdrawing) return;
        if(c.memory>0)
        {
            var threat=c.visible ? c.aimPoint : c.lastSeen+Vector3.up*(6*vs);
            // Смена видимой части цели не повод вскакивать за той же стеной.
            // Проверяем старый луч только на кромке. Пролом отменяет ожидание сразу.
            var center=c.body.Bounds.center;
            if(!Clear(threat,center,true))
            {
                c.shelterFrom=threat;
                c.shelterTime=.65f;
            }
            else if(c.shelterTime>0 && Clear(c.shelterFrom,center,true)) c.shelterTime=0;
            if(c.shelterTime>0)
            {
                c.inCover=true;
                BeginRifleStep(c,Intent.Cover,null,0,ref goal);
                return;
            }
            if(c.tacticTime>0 && c.decision.plan is (Intent.Reload or Intent.Cover))
            {
                // Навигация учитывает всю ширину тела. Даже рядом со свободным
                // лучом может потребоваться прыжок. Не лезем с открытым ружьём.
                if(c.passage.action==Intent.Climb && c.decision.firePoint==c.plannedGoal)
                {
                    BeginRifleStep(c,Intent.Reload,null,c.tacticTime,ref goal);
                    return;
                }
                ContinueRifleStep(c,ref goal);
                c.inCover=c.intent==Intent.Cover && !c.decision.firePoint.HasValue;
                return;
            }
            if(FindPosition(c,true,ref goal)) return;
        }
        BeginRifleStep(c,Intent.Reload,null,1.15f,ref goal);
    }

    bool Strafe(Creature c,float range,ref Vector3 goal)
    {
        float preferred=Training(c).distance*(c.anger>0 ? .25f : .52f);
        var forward=Flat(c.lastSeen-c.position).normalized;
        var right=Vector3.Cross(Vector3.up,forward);
        float advance=Mathf.Clamp(range-preferred,-2.4f,2.8f);
        if(c.wing!=0) c.strafeSide=c.wing;
        if(c.strafeSide==0) c.strafeSide=c.id%2==0?1:-1;
        Vector3 point=default;
        int chosen=0;
        bool bestLane=false;
        float best=float.NegativeInfinity;
        for(int i=0;i<8;i++)
        {
            int side=i%2==0?c.strafeSide:-c.strafeSide;
            var move=right*side*(i<4?2.3f:1.05f);
            if(i%4<2) move+=forward*advance;
            var p=c.position+move;
            if(!Loaded(p) || !c.body.Fits(p,vs) || c.body.Fits(p-Vector3.up*vs,vs) ||
                !Clear(c.body.Bounds.center,c.body.Bounds.center+move)) continue;
            float score= -Mathf.Abs(Flat(c.lastSeen-p).magnitude-preferred);
            bool lane=FireLane(c,Shoulder(c.body)+move,c.aimPoint);
            if(!lane && bestLane) continue;
            score+=ShadeBonus(c,p)+SidePreference(c,side);
            score-=Crowding(c,p);
            if(side==c.strafeSide) score+=c.wing==0?.7f:2;
            if(i<4) score+=.55f;
            if(lane==bestLane && score<=best) continue;
            best=score;
            bestLane=lane;
            chosen=side;
            point=p;
        }
        if(chosen==0) return false;
        KeepSide(c,chosen);
        c.strafeSide=chosen;
        BeginRifleStep(c,Intent.Strafe,point,.95f+.13f*(c.id%4),ref goal);
        return true;
    }

    // Записываем цель только после выбора пригодной точки.
    bool FindPosition(Creature c,bool hide,ref Vector3 goal)
    {
        var threat=c.visible ? c.aimPoint : c.lastSeen+Vector3.up*(6*vs);
        Vector3 point=default;
        float best=float.NegativeInfinity;
        var forward=Flat(c.lastSeen-c.position).normalized;
        var right=Vector3.Cross(Vector3.up,forward);
        int preference=c.id%2==0?1:-1;
        int chosen=0;
        bool bestCover=false;
        for(int i=0;i<12;i++)
        {
            int side=i%2==0 ? preference : -preference;
            int ring=i/4+1;
            Vector3 move=right*side*(1.15f*ring);
            if(i%4>=2) move+=forward*(hide?-1.4f:.8f);
            var candidate=c.position+move;
            if(!Loaded(candidate) || !c.body.Fits(candidate,vs) ||
                c.body.Fits(candidate-Vector3.up*vs,vs)) continue;
            var chest=candidate+Vector3.up*c.body.height*.55f;
            bool protectedSpot=!Clear(threat,chest,true);
            var shoulder=Shoulder(c.body)+move;
            if(!hide && !FireLane(c,shoulder,threat)) continue;
            if(!Clear(c.body.Bounds.center,chest)) continue;
            if(hide && bestCover && !protectedSpot) continue;
            float score=-move.magnitude-Crowding(c,candidate)+ShadeBonus(c,candidate)+SidePreference(c,side);
            if(hide)
            {
                score+=Vector3.Distance(candidate,c.lastSeen)-Vector3.Distance(c.position,c.lastSeen);
            }
            else if(protectedSpot) score+=3;
            if((!hide || protectedSpot==bestCover) && score<=best) continue;
            // Линия на уровне груди может пройти над забором. Короткий
            // отход на зарядке не должен превращаться в перелезание и обход.
            if(hide)
            {
                var knee=c.position+Vector3.up*(vs*1.5f);
                if(!Clear(knee,knee+move)) continue;
            }
            best=score;
            bestCover=protectedSpot;
            chosen=side;
            point=candidate;
        }
        if(chosen==0) return false;
        c.strafeSide=chosen;
        KeepSide(c,chosen);
        var plan=!hide ? Intent.Reposition : bestCover ? Intent.Cover : Intent.Reload;
        BeginRifleStep(c,plan,point,hide?1.15f:.65f,ref goal);
        return true;
    }
}
