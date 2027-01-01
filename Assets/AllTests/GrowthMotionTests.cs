#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

public static partial class GrowthChecks
{
    // Отдельный быстрый запуск без сцены и графического устройства.
    public static void Motion()
    {
        if(!Application.isBatchMode)throw new InvalidOperationException();
        try
        {
            VerifyMotion();
            Debug.Log("Growth motion PASS");
            UnityEditor.EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogException(e);UnityEditor.EditorApplication.Exit(1);}
    }

    public static void VerifyMotion()
    {
        var source=ResidentModel.Create(ResidentLook.Generate(777,1,ResidentLook.Build.М2,55));
        try
        {
            CheckStance(source);
            CheckLowStrike(source);
            CheckFootfalls();
            Motor(source,new GrowthBody(source));
            VillagePopulation.CheckCombatRoles(source);
            CheckPawLoss();
        }
        finally{ResidentModel.Release(source);}
    }

    static Quaternion CheckPlane(GrowthMotor motor)
    {
        var pose=motor.Pose;
        Check(V.Distance(pose*motor.normal,V.up)<.0001f,"Плоскость опор не совмещена с полом");
        return pose;
    }

    static void CheckFootfalls()
    {
        foreach(int count in new[]{4,8})
        {
            var legs=new GrowthMotor.Stance[count];
            for(int i=0;i<count;i++)
                legs[i]=new GrowthMotor.Stance{id=i+1,planned=new V(i%2==0?-1:1,0,i/2)};
            GrowthMotor.Sequence(legs,0);
            for(int i=0;i<count;i+=2)
            {
                Check(legs[i].pair==-legs[i+1].pair,"Синхронно поднялись обе лапы ряда");
                if(i>0)Check(legs[i].pair!=legs[i-2].pair,"Смежные лапы с одной стороны идут вместе");
            }
            if(count==4)Check(legs[0].beat==1 && legs[2].beat==2 && legs[1].beat==3 && legs[3].beat==4,
                "Неверная последовательность шагов на четырёх опорах");
        }
        var rig=new BlockRig{animal=Species.Horse};
        var p=new BlockRig.Input{speed=1,run=.5f,stepLength=2,direction=V.forward};
        for(int i=0;i<32;i++)
        {
            p.phase=i/32f;
            var left=AnimalRig.Step(rig,p,false,true,out float rear);
            var right=AnimalRig.Step(rig,p,true,false,out float front);
            Check(V.Distance(left,right)<.001f && Mathf.Abs(rear-front)<.001f,"На рыси распалась диагональ");
        }
    }

    static void CheckLowStrike(BlockModel source)
    {
        var giant=new GrowthBody(source);
        int cycle=0;
        foreach(string recipe in new[]{"Giant","Giant","LashArms"})
        {
            var e=GrowthEvent.Signal(recipe,777,1,++cycle,0,14,GrowthError.None);
            e.control=100;
            giant=GrowthRun.Apply(giant,e);
            Check(giant.tick>0,"Не выросла мутация "+recipe);
        }
        Check(giant.SizeFactor==4,"Неверный масштаб гиганта");
        Strike(giant,"Кулак");
        var bare=giant.Copy();
        bare.Sever(3);bare.Sever(4);
        Strike(bare,"Щупальце");
        var jaw=GrowthEvent.Signal("Jaw",777,1,++cycle,0,5,GrowthError.None);
        jaw.control=100;
        var bite=GrowthRun.Apply(bare,jaw);
        Check(bite.tick>0 && bite.nodes[bare.next].kind==GrowthKind.Jaw,"Челюсть гиганта");
        Strike(bite,"Укус",bare.next);

        void Strike(GrowthBody body,string label,int preferred=0)
        {
            var roles=preferred>0?new GrowthMotor.Roles{preferred=preferred}:null;
            var motor=GrowthMotor.Assess(body,roles:roles);
            var fx=GrowthEffects.Read(body,motor,.25f,false);
            var target=new V(0,1.5f,5);
            Check(!fx.Aim(motor,target+V.forward*64,.5f),label+" на недостижимой дистанции");
            Check(fx.Aim(motor,target,.5f) && motor.attacker==fx.attacker &&
                motor.strikePlan.id==fx.attacker,label+" не выбрал цепь для низкой цели");
            int id=motor.attacker;
            var tip=body.nodes[id];
            bool lash=tip.program=="LashArms";
            Check(motor.footCount==2 && motor.supports==4,label+" потеря стойки на ногах и щупальцах");
            Check(preferred>0?id==preferred:body.Usable(3)?tip.hand && id<32:lash && motor.attackSupport==id,
                $"{label} выбрана другая ветвь #{id} {tip.program}");
            var motion=new GrowthMotion{strikeTarget=target};
            var p=new BlockRig.Input{grounded=true,weaponHidden=true};
            var angles=new Dictionary<int,V>();
            var model=body.Materialize(source);
            const float dt=1/60f;
            try
            {
                float high=0,low=0;
                float lowest=float.PositiveInfinity;
                int lowNode=0,lowFrame=0;
                for(int i=-24;i<=96;i++)
                {
                    p.time+=dt;
                    model.rig.AdvanceGait(ref p,dt,V.zero,1,true);
                    float remaining=Mathf.Clamp((72-i)*.01f,0,.72f);
                    p.windup=Mathf.SmoothStep(0,1,(.72f-remaining)/.29f)*Mathf.SmoothStep(0,1,(remaining-.31f)/.12f);
                    p.thrust=Mathf.SmoothStep(0,1,(.43f-remaining)/.15f)*Mathf.SmoothStep(0,1,remaining/.28f);
                    motion.Prepare(body,motor,model.rig,p,dt,Matrix4x4.identity,null);
                    angles.Clear();
                    motion.Evaluate(model,body,motor,p,angles,out var root);
                    if(i==-1)high=root.y;
                    if(i==7)
                    {
                        // Проверка удара из незавершённого замаха не должна
                        // подменять последнюю измеренную позу на экране.
                        V before=motion.MassCenter;
                        Check(motion.TryStrikeContact(out var live,out _),label+" нет позы замаха");
                        var peak=p;peak.windup=0;peak.thrust=1;
                        var scratch=new Dictionary<int,V>();
                        motion.Evaluate(model,body,motor,peak,scratch,out var offset,sampleOnly:true);
                        var at=Matrix4x4.TRS(offset,motor.Pose,V.one);
                        Check(motion.TryStrikeContact(out var point,out var size,model,scratch,at,motor) &&
                            V.Distance(target,new Bounds(point,2*size).ClosestPoint(target))<.35f,
                            label+" промах в контрольной позе");
                        Check(motion.MassCenter==before && motion.TryStrikeContact(out var after,out _) &&
                            live==after,label+" контрольная поза сменила реальную");
                    }
                    if(i>=12 && i<=60)
                    {
                        var basis=Matrix4x4.TRS(root,motor.Pose,V.one);
                        foreach(var n in body.nodes.Values)
                        {
                            if(n.program!="LashArms" || body.Linked(id,n.id) || !body.Usable(n.id))continue;
                            var frame=basis*model.JointPose(n.id,angles);
                            V abs=new(Mathf.Abs(frame.m10),Mathf.Abs(frame.m11),Mathf.Abs(frame.m12));
                            float floor=frame.MultiplyPoint3x4(n.bounds.center).y-V.Dot(abs,n.bounds.extents);
                            if(floor<lowest){lowest=floor;lowNode=n.id;lowFrame=i;}
                            if(i==44 && n.hand)
                                Check(motion.Contact(n.id,out _,out bool moving) && !moving,
                                    label+" освободил второе щупальце");
                        }
                    }
                    if(i==44)
                    {
                        low=root.y;
                        Check(motion.TryStrikeContact(out var center,out var extents),label+" без области контакта");
                        var box=new Bounds(center,extents*2);
                        float miss=V.Distance(target,box.ClosestPoint(target));
                        Debug.Log($"Growth low strike {label} #{id} center {center:F3} extents {extents:F3} "+
                            $"gap {miss:F3} loaded {motion.Loaded}/{motor.supports} dip {high-low:F2}");
                        Check(motion.Loaded>0 && low<high-.25f,label+" без опоры или без пригибания");
                        Check(miss<.35f && Mathf.Abs(center.y-target.y)<1,label+" не попал по низкой цели");
                        if(preferred==0)
                        {
                            var frame=Matrix4x4.TRS(root,motor.Pose,V.one)*model.JointPose(id,angles);
                            var actual=frame.MultiplyPoint3x4(tip.bounds.center);
                            Check(V.Distance(actual,center)<.001f &&
                                V.Distance(target,frame.MultiplyPoint3x4(tip.bounds.ClosestPoint(
                                    frame.inverse.MultiplyPoint3x4(target))))<.1f,label+" расхождение модели с контактом");
                        }
                        if(lash)Check(!motion.Contact(id,out _,out _) && motion.Loaded<motor.supports,
                            "Атакующее щупальце осталось опорой");
                    }
                    if(i==96)
                    {
                        Debug.Log($"Growth floor {label} {lowest:F3} #{lowNode} frame {lowFrame}");
                        Check(lowest>-.45f && lowest<.2f,$"{label} нижняя грань опорной ветви {lowest:F3}");
                        Check(root.y>low+.25f,label+" не вернулся в стойку");
                        if(lash)Check(motion.Contact(id,out _,out _),"Щупальце не вернулось на пол");
                    }
                }
            }
            finally{ResidentModel.Release(model);}
        }
    }

    static float SoleDepth(GrowthMotor motor,V extents)
    {
        var n=motor.normal;
        return V.Dot(new V(Mathf.Abs(n.x),Mathf.Abs(n.y),Mathf.Abs(n.z)),extents);
    }

    static void CheckStance(BlockModel source)
    {
        var body=new GrowthBody(source);
        body.Sever(1);body.Sever(2);
        float crawl=GrowthMotor.Assess(body).CruiseFactor;
        for(int i=0;i<4;i++)
        {
            var e=GrowthEvent.Signal("Arm",777,1,i+1,0,14,GrowthError.None);
            e.control=100;e.direction=4;e.offsetX=i%2==0?-15:15;e.angle=i<2?23:-23;
            body=GrowthRun.Apply(body,e);
        }
        var motor=GrowthMotor.Assess(body);
        var stance=CheckPlane(motor);
        var fx=GrowthEffects.Read(body,motor,.25f,false);
        Check(motor.planted.TrueForAll(id=>id>=32 && body.nodes[id].hand) && motor.supports==4 && motor.footCount==0 && !motor.Crawling &&
            motor.MoveFactor*fx.Speed>1 && motor.MoveFactor>crawl,"Четыре руки вместо ног");
        var reject=new GrowthMotor.Roles();
        reject.excluded.Add(50);reject.excluded.Add(58);
        var pair=GrowthMotor.Assess(body,roles:reject);
        Check(pair.supports<motor.supports && pair.CruiseFactor*GrowthEffects.Read(body,pair,.25f,false).Speed<
            motor.CruiseFactor*fx.Speed,"Скорость без двух кистей");
        var model=body.Materialize(source);
        var angles=new Dictionary<int,V>();
        const float dt=1/60f;
        var motion=new GrowthMotion();
        var p=new BlockRig.Input{grounded=true,weaponHidden=true};
        V pos=default;
        V Frame(Func<V,float> ground,float speed=0)
        {
            motor.Step(body,dt,motion:motion);
            Check(Quaternion.Angle(stance,motor.Pose)<.1f,"Поворот тела во время шага");
            var delta=V.forward*(speed*motor.MoveFactor*dt);
            pos+=delta;p.time+=dt;
            model.rig.AdvanceGait(ref p,dt,delta,1,true);
            motion.Prepare(body,motor,model.rig,p,dt,Matrix4x4.Translate(pos),ground);
            angles.Clear();
            motion.Evaluate(model,body,motor,p,angles,out var root);
            return root;
        }
        try
        {
            VillagePopulation.CheckHandPace(body,model);
            for(int i=0;i<40;i++)Frame(null);
            Check(motion.Loaded==4 && motion.Margin>0,"Не все четыре кисти удерживают вес");
            var used=new HashSet<int>();
            for(int i=0;i<130;i++)
            {
                Frame(null,5);
                Check(motor.MoveFactor>0,"Остановка во время переноса кисти");
                foreach(int id in motor.planted)if(motion.Contact(id,out _,out bool swing) && swing)used.Add(id);
            }
            Check(used.Count==4 && pos.z>8,"Не все руки участвуют в разгоне");
            for(int i=0;i<60;i++)Frame(null);
            float full=motor.MoveFactor;
            for(int i=0;i<50;i++)Frame(at=>at.x>0?0:float.NaN);
            float partial=motor.MoveFactor;
            Check(motion.Loaded==2 && partial>0 && partial<full,
                $"При потере двух кистей {motion.Loaded} опор, скорость {partial} из {full}");
            motor.Step(body,0,motion:motion);
            Check(motor.MoveFactor==partial && Quaternion.Angle(stance,motor.Pose)<.1f,"Смена опоры на паузе");
            motor=GrowthMotor.Reassess(body,motor);
            Check(Quaternion.Angle(stance,CheckPlane(motor))<.1f,"Поворот при переоценке на краю");
            for(int i=0;i<90;i++)Frame(_=>float.NaN);
            Check(motion.Loaded==0 && motor.MoveFactor<partial,"Нет замедления над провалом");
            for(int i=0;i<140;i++)Frame(null);
            Check(motion.Loaded==4 && motor.MoveFactor>.9f && Mathf.Approximately(motor.MoveFactor,full),
                "Скорость на четырёх кистях не восстановилась");
            Debug.Log($"Growth four hands PASS {used.Count} pace {fx.Speed:F2} distance {pos.z:F2}");
        }
        finally{ResidentModel.Release(model);}

        body=new GrowthBody(source);
        body.Sever(1);body.Sever(3);body.Sever(4);
        motor=GrowthMotor.Assess(body);
        stance=CheckPlane(motor);
        Check(motor.Hopping && motor.MoveFactor>crawl,$"Одна нога {motor.normal} край {motor.margin}");
        motion.Reset();pos=default;p=new BlockRig.Input{grounded=true,weaponHidden=true};
        model=body.Materialize(source);
        try
        {
            for(int i=0;i<40;i++)Frame(null);
            int flights=0,landings=0;
            float high=float.MinValue,low=float.MaxValue;
            bool up=false;
            for(int i=0;i<240;i++)
            {
                var root=Frame(null,3);
                high=Mathf.Max(high,root.y);low=Mathf.Min(low,root.y);
                bool swing=motion.Swinging>0;
                if(swing && !up)flights++;
                if(!swing && motion.Loaded==1)landings++;
                up=swing;
                Check(motor.MoveFactor>0,"Остановка при подскоке");
            }
            Debug.Log($"Growth hop {flights} contacts {landings} lift {high-low:F2} distance {pos.z:F2}");
            Check(flights>=3 && landings>6 && high-low>.15f && pos.z>4,"Нет толчка единственной ногой");
        }
        finally{ResidentModel.Release(model);}
    }

    static void CheckMotion(BlockModel source,GrowthBody start,GrowthBody back)
    {
        var model=back.Materialize(source);
        var arena=new GrowthArena();
        var motor=GrowthMotor.Assess(back);
        var stance=CheckPlane(motor);
        var angles=new Dictionary<int,V>();
        const float dt=1/60f;
        try
        {
            arena.Reset();
            var anchors=new Dictionary<int,V>();
            var lifted=new HashSet<int>();
            float error=0,worst=0,lift=0;
            V hip=default,knee=default,shoulder=default;
            float hipSweep=0,kneeSweep=0,shoulderSweep=0;
            int samples=0;
            for(int i=0;i<270;i++)
            {
                if(i==32)arena.walking=true;
                if(i==82)arena.Pivot();
                if(i%15==0)motor=GrowthMotor.Reassess(back,motor);
                arena.Advance(back,motor,model.rig,dt);
                Check(Quaternion.Angle(stance,CheckPlane(motor))<.1f,"Смена плоскости во время шага");
                angles.Clear();
                arena.motion.Evaluate(model,back,motor,arena.input,angles,out V offset);
                if(i==30)Check(arena.motion.Loaded==motor.supports,$"Нагружено {arena.motion.Loaded} из {motor.supports}");
                if(i==30){hip=angles[32];knee=angles[33];shoulder=angles[3];}
                if(i>32 && i<120)
                {
                    hipSweep=Mathf.Max(hipSweep,V.Distance(hip,angles[32]));
                    kneeSweep=Mathf.Max(kneeSweep,V.Distance(knee,angles[33]));
                    shoulderSweep=Mathf.Max(shoulderSweep,V.Distance(shoulder,angles[3]));
                }
                Check(arena.motion.Contacts>=2,"Отрыв всех опор");
                if(i<32 || i>230)Check(arena.motion.Swinging==0,$"Шаг на месте в кадре {i}, поднято {arena.motion.Swinging}");
                foreach(var pair in angles)
                {
                    var part=model.GetPart(pair.Key);
                    Check(float.IsFinite(pair.Value.sqrMagnitude) && (pair.Key<32 || part.Limit(pair.Value)==pair.Value),
                        "Пределы сустава "+pair.Key);
                }
                foreach(int id in motor.planted)
                {
                    var n=back.nodes[id];
                    Check(arena.motion.Contact(id,out var target,out bool moving),"Потерян контакт");
                    if(moving)
                    {
                        lifted.Add(id);anchors.Remove(id);
                        lift=Mathf.Max(lift,target.y);
                        continue;
                    }
                    var at=arena.displacement+arena.Facing*target;
                    if(anchors.TryGetValue(id,out var previous))Check(V.Distance(at,previous)<.0001f,"Скольжение цели");
                    anchors[id]=at;
                    if(i<12)continue;
                    var point=model.JointPose(id,angles).MultiplyPoint3x4(n.bounds.center);
                    V sole=offset+motor.Pose*point-V.up*SoleDepth(motor,n.bounds.extents);
                    float miss=V.Distance(sole,target);
                    worst=Mathf.Max(worst,miss);error+=miss;samples++;
                }
            }
            Debug.Log($"Growth stance {samples} mean {error/samples:F4}, max {worst:F4}, lift {lift:F3}, moved {lifted.Count}");
            Check(lifted.Count==motor.supports && lift>.25f && samples>400,"Цикл переноса опор");
            Check(arena.displacement.z==5.5f && Quaternion.Angle(arena.Facing,Quaternion.Euler(0,90,0))<.1f,"Ход и поворот");
            Check(error/samples<.01f && worst<.04f,"Ошибка постановки стопы");
            Check(hipSweep>8 && kneeSweep>12 && shoulderSweep>5,"Нет работы бедра, колена или свободного плеча");
            var cut=back.Copy();
            int survivor=motor.planted[1];
            Check(arena.motion.Contact(survivor,out V planted,out _),"Нет опоры перед отсечением");
            cut.Sever(motor.planted[0]);
            arena.motion.FollowCopy(cut);
            Check(arena.motion.Contact(survivor,out V held,out _) && held==planted &&
                arena.motion.Contacts==motor.supports-1,"Сброс опор соседних ног");
            var remaining=GrowthMotor.Reassess(cut,motor);
            CheckPlane(remaining);
            Check(remaining.supports>=motor.supports-1 && remaining.planted.Contains(survivor) &&
                !remaining.planted.Contains(motor.planted[0]),"Сброс опор при утрате ноги");
            foreach(var id in motor.planted)if(cut.nodes[id].foot)cut.Sever(id);
            var lost=GrowthMotor.Reassess(cut,remaining);
            var replacement=CheckPlane(lost);
            Check(lost.supports>=2 && Quaternion.Angle(replacement,stance)>1,"Нет новой опоры после отсечения");
            foreach(int id in lost.planted)Check(cut.Usable(id),"Опора на отсечённую ногу");
            for(int i=0;i<100;i++)
            {
                lost.Step(cut,dt);
                Check(Quaternion.Angle(replacement,lost.Pose)<.1f,"Запоздалый поворот после отсечения");
            }
            var p=arena.input;
            var world=Matrix4x4.TRS(new V(8,3,-4),Quaternion.Euler(0,30,0),V.one*.25f);
            for(int i=0;i<30;i++)arena.motion.Prepare(back,motor,model.rig,p,dt,world,_=>3.125f);
            foreach(int id in motor.planted)
                Check(arena.motion.Contact(id,out V target,out _) && Mathf.Abs(target.y-.5f)<.001f,"Высота ступени");
            arena.motion.Prepare(back,motor,model.rig,p,dt,world,_=>float.NaN);
            Check(arena.motion.Contacts==0,"Опора над провалом");
            p.grounded=false;p.air=1;
            arena.motion.Prepare(back,motor,model.rig,p,dt,world,_=>throw new Exception("Запрос пола в воздухе"));
            Check(arena.motion.Contacts==0 && arena.motion.Swinging==0,"Полёт");
            p.air=0;p.swim=1;
            arena.motion.Prepare(back,motor,model.rig,p,dt,world,null);
            Check(arena.motion.Contacts==0,"Опора в воде");
            for(int i=0;i<4;i++)arena.Cycle();
            arena.walking=arena.run=true;
            for(int i=0;i<150;i++)
            {
                arena.Advance(back,motor,model.rig,dt);
                angles.Clear();
                arena.motion.Evaluate(model,back,motor,arena.input,angles,out V root);
                Check(float.IsFinite(root.sqrMagnitude) && arena.motion.Contacts>=2,"Опора на ступени");
            }
            Check(arena.displacement.z==5.5f && arena.displacement.y>.69f,"Бег на ступень");
            arena.Cycle();
            CheckBalancer(back,model.rig);
            CheckActorMotion(model,back,motor);
            CheckHandSupport(source,start);
            CheckLimbJoints(source,start,back);
        }
        finally{arena.Dispose();ResidentModel.Release(model);}

        var extra=GrowthEvent.Signal("Elbow",777,1,1,0,6,GrowthError.None);
        extra.control=100;
        var divided=GrowthRun.Apply(start,extra);
        var revised=divided.Materialize(source);
        try
        {
            var limb=revised.rig.leftLeg;
            Check(divided.nodes[limb.end].parent==32 && limb.Valid(revised),"Вставленный сустав голени");
            angles.Clear();
            angles[32]=new V(22,-12,6);
            var target=revised.GetPart(limb.end).pivot+new V(-.1f,.75f,.45f);
            BlockRig.Solve(revised,angles,limb,target,V.forward,Quaternion.identity,1);
            var sole=revised.JointPose(limb.end,angles);
            Check(V.Distance(sole.MultiplyPoint3x4(revised.GetPart(limb.end).pivot),target)<.01f &&
                Quaternion.Angle(sole.rotation,Quaternion.identity)<.1f && angles[32].x==22,
                "Опора стопы через дополнительный сустав");
        }
        finally{ResidentModel.Release(revised);}

        foreach(string recipe in new[]{"Wings","Tentacle","Arm","Croc","Spider"})
        {
            var signal=GrowthEvent.Signal(recipe,777,1,1,0,recipe=="Croc"?5:14,GrowthError.None);
            signal.control=100;
            var body=GrowthRun.Apply(start,signal);
            Check(body.Usable(32),"Не выросла ветвь "+recipe);
            var copy=body.Materialize(source);
            try
            {
                var m=GrowthMotor.Assess(body);
                arena.Reset();
                V Pose()
                {
                    angles.Clear();
                    arena.motion.Evaluate(copy,body,m,arena.input,angles,out _);
                    return angles[32];
                }
                for(int i=0;i<35;i++)arena.Advance(body,m,copy.rig,dt);
                V idle=Pose();
                Check(idle==Pose(),"Повтор расчёта изменил позу");
                Check(float.IsFinite(arena.motion.MassCenter.sqrMagnitude) && arena.motion.MassCenter.y>0,
                    "Центр масс "+recipe);
                if(recipe=="Tentacle")
                {
                    var end=body.nodes[33];
                    var axis=V.Cross(end.bounds.center-end.pivot,V.up);
                    if(axis.sqrMagnitude<.001f)axis=V.right;
                    arena.motion.Strike(body,end.id,axis.normalized,default,1);
                    var prior=angles[33];
                    Check(Pose()==idle && angles[33]==prior,"Импульс на паузе");
                    arena.Advance(body,m,copy.rig,dt);
                    var parent=Pose();
                    Check((angles[33]-prior).magnitude>4 && (parent-idle).magnitude>1,
                        "Импульс не прошёл через шарниры щупальца");
                }
                arena.Attack();
                for(int i=0;i<18;i++)arena.Advance(body,m,copy.rig,dt);
                V strike=Pose();
                Check((idle-strike).magnitude>.1f,"Неподвижная ветвь "+recipe);
                if(recipe=="Wings")Check(Mathf.Abs(strike.z+angles[33].z)<.001f,"Асимметрия крыльев");
                if(recipe=="Tentacle")Check((angles[33]-strike).magnitude>1,"Нет волны щупальца");
                body.nodes[32].injury=1;
                angles.Clear();
                arena.motion.Evaluate(copy,body,m,arena.input,angles,out _);
                Check(!angles.ContainsKey(32) && (recipe!="Tentacle" || !angles.ContainsKey(33)),"Движение мёртвой ветви");
            }
            finally{ResidentModel.Release(copy);}
        }
    }

    static void CheckPawLoss()
    {
        var source=AnimalModel.Create(Species.Dog);
        BlockModel model=null;
        try
        {
            var body=new GrowthBody(source,false);
            var intact=GrowthMotor.Assess(body);
            var rig=source.rig;
            Check(intact.supports==4 && intact.planted.Contains(rig.leftLeg.end),"Нет четырёх лап до отсечения");
            foreach(int paw in intact.planted)
            {
                var test=GrowthMotor.Assess(body,roles:new GrowthMotor.Roles{preferred=paw});
                GrowthEffects.Read(body,test,.25f,false);
                Check(test.attacker==paw && test.attackSupport==paw,"Не выбрана опорная лапа для выпада");
                var strike=new GrowthMotion{strikeTarget=new V(0,1.5f,3)};
                var pose=new Dictionary<int,V>();
                var p=new BlockRig.Input{grounded=true,weaponHidden=true,thrust=1};
                strike.Prepare(body,test,rig,p,1/60f,Matrix4x4.identity,null);
                strike.Evaluate(source,body,test,p,pose,out var origin);
                Check(float.IsFinite(origin.sqrMagnitude),"Высота корпуса при атаке лапой");
                foreach(var a in pose.Values)Check(float.IsFinite(a.sqrMagnitude),"Сустав при атаке лапой");
            }
            body.Sever(rig.leftLeg.upper);
            model=body.Materialize(source);
            var motor=GrowthMotor.Reassess(body,intact);
            var stance=CheckPlane(motor);
            Check(!body.Usable(rig.leftLeg.end) && motor.supports==3 &&
                motor.planted.Contains(rig.rightLeg.end) && motor.planted.Contains(rig.leftArm.end) &&
                motor.planted.Contains(rig.rightArm.end),"Не найдены три уцелевшие лапы");
            var motion=new GrowthMotion();
            var angles=new Dictionary<int,V>();
            var input=new BlockRig.Input{grounded=true,weaponHidden=true};
            for(int i=0;i<=60;i++)
            {
                motor.Step(body,1/60f,motion);
                Check(Quaternion.Angle(stance,motor.Pose)<.1f,"Вращение корпуса на трёх лапах");
                motion.Prepare(body,motor,model.rig,input,1/60f,Matrix4x4.identity,null);
                angles.Clear();
                motion.Evaluate(model,body,motor,input,angles,out V root);
                Check(float.IsFinite(root.sqrMagnitude),"Положение корпуса на трёх лапах");
                foreach(var a in angles.Values)Check(float.IsFinite(a.sqrMagnitude),"Сустав на трёх лапах");
            }
            Check(motion.Loaded==3 && motor.MoveFactor>0,"Три лапы не приняли вес");
        }
        finally{if(model)ResidentModel.Release(model);ResidentModel.Release(source);}
    }

    static void CheckLimbJoints(BlockModel source,GrowthBody start,GrowthBody back)
    {
        var arm=GrowthEvent.Signal("Arm",777,1,1,0,14,GrowthError.None);
        arm.control=100;arm.direction=6;
        var side=GrowthRun.Apply(start,arm);
        var joint=GrowthEvent.Signal("Elbow",777,1,1,0,33,GrowthError.None);
        joint.control=100;
        var split=GrowthRun.Apply(back,joint);
        var angles=new Dictionary<int,V>();
        foreach(var body in new[]{side,split})
        {
            var model=body.Materialize(source);
            try
            {
                if(body==side)CheckRotatedFeet(model,body);
                var motion=new GrowthMotion();
                // В поперечной стойке боковая кисть сама может быть
                // опорой. Здесь проверяем свободный мах, без подмены его IK.
                var roles=body==side?new GrowthMotor.Roles{hands=0}:null;
                var motor=GrowthMotor.Assess(body,roles:roles);
                CheckPlane(motor);
                var p=new BlockRig.Input{grounded=true,weaponHidden=true};
                V idle=default;
                float elbowSweep=0;
                for(int i=0;i<80;i++)
                {
                    p.time=i/60f;
                    if(i>=40){p.phase=(i-40)/40f;p.speed=1;p.direction=V.forward;}
                    motion.Prepare(body,motor,model.rig,p,1/60f,Matrix4x4.identity,null);
                    angles.Clear();
                    motion.Evaluate(model,body,motor,p,angles,out V root);
                    var tip=body.nodes[34];
                    V point=model.JointPose(34,angles).MultiplyPoint3x4(tip.bounds.center);
                    if(body==side)
                    {
                        if(i==39)
                        {
                            idle=angles[33];
                            Debug.Log($"Growth arm supports {string.Join(",",motor.planted)} normal {motor.normal} "+
                                $"upper {angles[32]} lower {idle} hand {tip.bounds.center} → {point}");
                            Check(!motor.planted.Contains(34) && point.y<tip.bounds.center.y-.5f && idle.x< -10,
                                $"Боковая рука осталась прямой, {motor.normal} {point} {idle}");
                        }
                        if(i>=40)elbowSweep=Mathf.Max(elbowSweep,V.Distance(idle,angles[33]));
                        if(i==79)
                        {
                            Debug.Log($"Growth arm elbow sweep {elbowSweep:F1}°");
                            Check(elbowSweep>6,"Свободный локоть застыл на ходу");
                        }
                    }
                    else if(i==39)
                    {
                        V sole=root+motor.Pose*point-V.up*SoleDepth(motor,tip.bounds.extents);
                        bool active=motion.Contact(34,out V target,out _);
                        Check(tip.parent==back.next && angles[33].x>5 && angles.ContainsKey(back.next) &&
                            active && V.Distance(sole,target)<.04f,
                            $"Новая нога со вставным суставом #{tip.parent}, {angles[33]} {sole} {target}");
                    }
                }
            }
            finally{ResidentModel.Release(model);}
        }
    }

    static void CheckRotatedFeet(BlockModel model,GrowthBody body)
    {
        var m=GrowthMotor.Assess(body);
        CheckPlane(m);
        Check(m.normal.z<-.7f && m.planted.Contains(8) && m.planted.Contains(9),
            "Не воспроизвелась опора на животе");
        var p=new BlockRig.Input{grounded=true,weaponHidden=true};
        var motion=new GrowthMotion();
        var angles=new Dictionary<int,V>();
        V origin=default;
        float error=0;
        int samples=0,moved=0;
        const float dt=1/60f;
        for(int i=0;i<180;i++)
        {
            V delta=i<30?V.zero:V.forward*dt;
            origin+=delta;p.time+=dt;
            model.rig.AdvanceGait(ref p,dt,delta,1,true);
            motion.Prepare(body,m,model.rig,p,dt,Matrix4x4.Translate(origin),null);
            angles.Clear();
            motion.Evaluate(model,body,m,p,angles,out V root);
            if(i<15)continue;
            if(i==29)Check(motion.Loaded==m.supports && motion.Contacts==m.supports,"Двойной учёт опор");
            for(int id=8;id<=9;id++)
            {
                Check(motion.Contact(id,out V target,out bool moving),"Нет якоря штатной стопы");
                if(moving){moved|=1<<(id-8);continue;}
                var foot=body.nodes[id];
                var point=model.JointPose(id,angles).MultiplyPoint3x4(foot.bounds.center);
                V sole=root+m.Pose*point-V.up*SoleDepth(m,foot.bounds.extents);
                error=Mathf.Max(error,V.Distance(sole,target));
                samples++;
            }
        }
        Debug.Log($"Growth prone contacts {samples} moved {moved} max {error:F4}");
        Check(error<.04f && samples>150 && moved==3,"Штатные стопы не удержали опору лёжа");
        motion.Prepare(body,m,model.rig,p,dt,Matrix4x4.Translate(origin),_=>float.NaN);
        motion.Prepare(body,m,model.rig,p,dt,Matrix4x4.Translate(origin),_=>float.NaN);
        Check(motion.Loaded==0,"Штатные стопы нагружены над ямой");
    }

    static void CheckHandSupport(BlockModel source,GrowthBody start)
    {
        var body=start.Copy();
        body.Sever(1);body.Sever(2);
        var arena=new GrowthArena();
        var model=body.Materialize(source);
        try
        {
            arena.Reset();
            arena.roles.preferred=12;
            var motor=GrowthMotor.Assess(body,roles:arena.roles);
            var fx=GrowthEffects.Read(body,motor,.25f,false);
            Check(motor.Crawling && motor.planted.Contains(12) && motor.planted.Contains(13),
                "Нет опоры на руки после утраты ног");
            Check(motor.attacker==12 && motor.attackSupport==12 && fx.attacker==motor.attacker,
                "Опорная кисть не назначена для удара");
            var angles=new Dictionary<int,V>();
            void Step()
            {
                arena.Advance(body,motor,model.rig,1/60f);
                angles.Clear();
                arena.motion.Evaluate(model,body,motor,arena.input,angles,out V root);
                Check(float.IsFinite(root.sqrMagnitude),"Положение корпуса на руках");
                foreach(var pair in angles)
                    Check(float.IsFinite(pair.Value.sqrMagnitude),"Поза на руках");
            }
            for(int i=0;i<30;i++)Step();
            Check(arena.motion.Contacts==2 && arena.motion.Loaded==2,"Контакты кистей");
            Check(angles[10].x< -6 && angles[11].x< -6,"Опора на выпрямленные локти");
            var rest=angles[3];
            arena.Attack();
            for(int i=0;i<24;i++)Step();
            Check(!arena.motion.Contact(12,out _,out _) && arena.motion.Contact(13,out _,out bool swing) &&
                !swing && arena.motion.Loaded==1 && V.Distance(rest,angles[3])>5,"Удар с переносом веса");
            for(int i=0;i<45;i++)Step();
            Check(arena.motion.Loaded==2,"Не вернулась опора после выпада");
            CheckHandActor(model,body,motor);
            arena.walking=true;
            bool waited=false,resumed=false;
            for(int i=0;i<180;i++)
            {
                Step();
                if(!waited && arena.motion.Contact(13,out _,out bool moving) && moving)
                {
                    Check(!arena.motion.CanRelease(motor),"Перенос веса на кисть в воздухе");
                    arena.Attack();waited=true;
                }
                if(waited && arena.input.windup>0)
                {
                    Check(arena.motion.Contact(13,out _,out bool raised) && !raised,"Замах без опоры");
                    resumed=true;break;
                }
            }
            Check(waited && resumed,"Не дождались постановки второй кисти");
            arena.Reset();
            arena.roles.excluded.Add(12);
            motor=GrowthMotor.Assess(body,roles:arena.roles);
            GrowthEffects.Read(body,motor,.25f,false);
            Step();
            Check(!arena.motion.Contact(12,out _,out _) && motor.attackSupport==0 && motor.attacker==12,
                "Свободный удар после запрета опоры");
            arena.roles.excluded.Clear();
            body=body.Copy();body.Sever(12);body.Sever(13);
            arena.motion.FollowCopy(body);
            motor=GrowthMotor.Assess(body,roles:arena.roles);
            GrowthEffects.Read(body,motor,.25f,false);
            for(int i=0;i<30;i++)Step();
            Check(arena.motion.Contact(10,out _,out _) && arena.motion.Contact(11,out _,out _),
                "Не найдены опоры на предплечьях после утраты кистей");
        }
        finally{arena.Dispose();ResidentModel.Release(model);}
    }

    static void CheckHandActor(BlockModel model,GrowthBody body,GrowthMotor motor)
    {
        var go=new GameObject("Проверка позы без ног");
        try
        {
            var actor=go.AddComponent<BlockModelActor>();
            actor.model=model;actor.growthBody=body;actor.growthMotor=motor;
            actor.WeaponHidden=true;
            actor.Rebuild();
            actor.tissue=TissueBody.Create(model,true,new BodyScars(),actor,body);
            Check(actor.tissue!=null && actor.tissue.Alive && !actor.tissue.CanWalk,"Ткань без ног");
            const float dt=1/60f;
            for(int i=0;i<30;i++)
            {
                actor.PrepareRig(dt,V.zero,true,false,0,_=>0);
                actor.Advance(dt);
            }
            Check(Quaternion.Angle(actor.Joint(14).parent.localRotation,motor.Pose)<.1f &&
                actor.CanReleaseSupport(motor),"Поза на руках перезаписана");
        }
        finally{ResidentModel.Free(go);}
    }

    static void CheckBalancer(GrowthBody body,BlockRig rig)
    {
        var control=new GrowthArena();
        var preview=new GrowthArena();
        var motor=GrowthMotor.Assess(body);
        CheckPlane(motor);
        const float dt=1/60f;
        float probe=rig.probe,lift=rig.lift,stride=rig.stride;
        preview.tuning=new GrowthArena.Tuning{probe=0,lift=.5f,stride=.75f,speed=.5f,duration=2,amplitude=.5f};
        control.Reset();preview.Reset();
        var tuned=preview.PreviewRig(rig);
        Check(tuned.probe==0 && tuned.lift==lift*.5f && tuned.stride==stride*.75f,"Параметры шага");
        Check(control.PreviewRig(rig).probe==probe && rig.probe==probe && rig.lift==lift && rig.stride==stride,
            "Балансер изменил исходный скелет или соседнее окно");
        var world=Matrix4x4.identity;
        control.motion.Prepare(body,motor,control.PreviewRig(rig),control.input,dt,world,_=>.5f);
        preview.motion.Prepare(body,motor,tuned,preview.input,dt,world,_=>.5f);
        Check(control.motion.Contacts>0 && preview.motion.Contacts==0,"Предел поиска опоры");
        control.Reset();preview.Reset();
        control.run=control.walking=preview.run=preview.walking=true;
        control.Attack();preview.Attack();
        control.Advance(body,motor,rig,dt);
        preview.Advance(body,motor,rig,dt);
        Check(control.displacement.z>0 && Mathf.Approximately(preview.displacement.z*2,control.displacement.z),
            "Темп бега");
        control.walking=preview.walking=false;
        for(int i=1;i<48;i++)
        {
            control.Advance(body,motor,rig,dt);
            preview.Advance(body,motor,rig,dt);
        }
        Check(control.input.thrust==0 && preview.input.thrust>.3f && preview.input.thrust<=.5f,
            "Длительность и амплитуда выпада");
        preview.tuning=new GrowthArena.Tuning();
        Check(preview.PreviewRig(rig).probe==probe && tuned.lift==lift && tuned.stride==stride,"Сброс балансера");
    }

    static void CheckActorMotion(BlockModel model,GrowthBody body,GrowthMotor motor)
    {
        var go=new GameObject("Проверка опор в мире");
        try
        {
            var actor=go.AddComponent<BlockModelActor>();
            actor.model=model;actor.growthBody=body;actor.growthMotor=motor;
            actor.WeaponHidden=true;
            actor.Rebuild();
            int calls=0;
            float Height(V point){calls++;return 0;}
            foreach(int fps in new[]{30,60,120})
            {
                float dt=1f/fps;
                var previous=new Dictionary<int,V>();
                int still=0,steps=0;
                float highest=0;
                for(int i=0;i<fps*3;i++)
                {
                    var move=V.right*(dt*1.1f);
                    go.transform.position+=move;
                    actor.PrepareRig(dt,move,true,false,0,Height);
                    actor.Advance(dt);
                    int probes=calls;
                    foreach(int id in motor.planted)
                    {
                        var n=body.nodes[id];
                        var surface=actor.Surfaces[id].transform;
                        var transform=surface.localToWorldMatrix;
                        var e=n.bounds.extents;
                        V sole=transform.MultiplyPoint3x4(n.bounds.center);
                        sole.y-=Mathf.Abs(transform.m10)*e.x+Mathf.Abs(transform.m11)*e.y+Mathf.Abs(transform.m12)*e.z;
                        Check(float.IsFinite(sole.sqrMagnitude),"Недопустимая координата стопы");
                        if(i>fps/2)
                        {
                            highest=Mathf.Max(highest,sole.y);
                            if(V.Distance(previous[id],sole)<.001f && Mathf.Abs(sole.y)<.002f)still++;
                            if(sole.y>.05f)steps++;
                        }
                        previous[id]=sole;
                    }
                    actor.Apply();
                    Check(probes==calls,"Повторный запрос высоты из Apply");
                }
                Debug.Log($"Growth actor {fps} fps, planted {still}, lifted {steps}, height {highest:F3}");
                Check(still>fps*3 && steps>fps && highest>.08f,"Контакты на ходу при "+fps+" кадрах/с");
            }
        }
        finally{ResidentModel.Free(go);}
    }
}
#endif
