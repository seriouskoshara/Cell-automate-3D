using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

internal sealed partial class VillagePopulation : IDisposable
{
    internal sealed partial class Creature
    {
        internal ActorLife life;
        internal int observedDamage;
        internal PlayerController body;
        internal ActorContact contact;
        internal WeaponMount mount;
        internal float idleSound;
        internal float poseDelay,poseInterval,decisionTime,decisionInterval;
        internal bool decisionDue;
        internal Vector3 skippedMovement;
        internal double lastTravel;
        internal CreatureProfile profile;
        internal float diameter => profile.diameter*sizeFactor;
        internal float height => DesiredHeight;
        internal float speed => life.settings.walkSpeed;
        internal float force;
        internal float mass=>life.bodyMass;
        internal bool excluded;
        internal bool Alive => !excluded && !retired && !life.Dead;
    }

    VoxelWorld world;
    MaterialRegistry registry;
    MaterialLibrary library;
    // Один снимок на забег, в том числе для шаблонов и фонового роста.
    BodyMaterials tissues=BodyMaterials.Default;
    CellOperations ops;
    PlayerController hero;
    BlockModel human;
    Shooter shooter;
    internal readonly List<Creature> active=new();
    readonly List<Creature> corpses=new();
    readonly Dictionary<Species,BlockModel> shapes=new();
    float refresh;
    readonly Queue<Creature> pendingWake=new();

    bool CanDeferWake(Creature c)
    {
        if(renderer==null || fullRadius<0 || !c.HasGrowth || c.growing>0 || c.memory>0 || c.anger>0 ||
            c.morale.fleeing || c.morale.fear>0 || DistanceBand(c)==0)return false;
        float range=Mathf.Max(heroSight.range,heroSight.radius)+4;
        if((hero.pos-c.position).sqrMagnitude<range*range ||
            renderer.BodyVisible(new Bounds(c.position,Vector3.one*8)))return false;
        var point=Vector3Int.FloorToInt(c.position/vs);
        var flags=world.materials.Flags(world.ChunkOf(world.Idx(point.x,point.y,point.z)));
        return (flags&(ChunkFlags.Gas|ChunkFlags.Effect|ChunkFlags.Liquid|ChunkFlags.TickRule))==0;
    }

    void WakeBackground()
    {
        if(pendingWake.Count==0)return;
        long start=PerfStats.Now();
        do
        {
            var c=pendingWake.Dequeue();
            if(c.body!=null || c.returnCycle!=0 || !c.Alive || !Loaded(c.position))continue;
            Sober(c);
            Wake(c);
        }while(pendingWake.Count>0 && PerfStats.ToMs(PerfStats.Now()-start)<2);
    }

    int fullRadius=-1;
    VoxelRenderer renderer;

    internal void SetActivity(int radius,VoxelRenderer view)
    {
        fullRadius=radius;
        renderer=view;
    }

    // Та же метрика, что в расписании мира. Координаты мировые, без
    // зависимости от физических номеров слотов после сдвига окна.
    int DistanceBand(Creature c)
    {
        if(fullRadius<0) return 0;
        float width=vs*VoxelWorld.ChunkSize;
        int dx=Mathf.FloorToInt(c.position.x/width)-Mathf.FloorToInt(hero.pos.x/width);
        int dz=Mathf.FloorToInt(c.position.z/width)-Mathf.FloorToInt(hero.pos.z/width);
        int outside=Mathf.Max(Mathf.Abs(dx),Mathf.Abs(dz))-fullRadius;
        return outside<=0 ? 0 : outside<=SimScheduler.ReducedRings ? 1 : 2;
    }

    // Perception, tactics, attacks and the movement controller run independently.
    // Only the skeleton can wait. A live attack or shot needs its contact pose.
    float PosePeriod(Creature c)
    {
        var body=c.body;
        if(renderer==null || !body.Actor || body.Striking || body.Climbing || c.diving ||
            c.charge>0 || c.stagger>0 || c.rifle!=null && body.Aiming)return 0;
        if(!body.HiddenFromPlayer)
        {
            if(DistanceBand(c)==0)return 0;
            var bounds=body.Bounds;
            bounds.Expand(4f);
            return renderer.BodyVisible(bounds)?0:.1f;
        }
        // Keep a close pursuer's hands current, including combat with other NPCs.
        // Visibility here is the player's sight, not the NPC's own line of sight.
        float distance=(body.pos-hero.pos).sqrMagnitude;
        if(c.target!=null && c.target!=hero)
            distance=Mathf.Min(distance,(body.pos-c.target.pos).sqrMagnitude);
        float contact=Mathf.Max(2,Reach(c)+.5f);
        if(distance<contact*contact)return 1f/15;
        if(c.visible || c.memory>0 || c.morale.fleeing || c.substance!=0)return .125f;
        return distance<100?.2f:1f/3;
    }

    void Animate(Creature c,Vector3 start,float dt)
    {
        float interval=PosePeriod(c);
        if(interval>0)
        {
            float due=c.poseInterval==interval?interval:interval*((c.id%17)+1)/17;
            if(c.poseDelay+dt<due)
            {
                c.poseDelay+=dt;
                c.skippedMovement+=Flat(c.body.pos-start);
                return;
            }
        }
        c.poseInterval=interval;
        UpdatePose(c,dt);
    }

    // Visibility is resolved after movement but before rendering. If we skipped
    // this step, its travel is already included in skippedMovement.
    internal void Reveal(Creature c)
    {
        if(c.life.tissue is TissueBody tissue && tissue.pendingVisual)woundMeshes.Schedule(tissue);
        if(c.poseDelay<=0 || c.growing>0 || hero.life.Dead)return;
        c.poseInterval=0;
        UpdatePose(c,0);
    }

    void UpdatePose(Creature c,float step)
    {
        float dt=step+c.poseDelay;
        if(c.body.Actor) c.body.Actor.CoverPose(c.inCover,dt);
        if(c.Person) Pose(c,dt);
        else if(c.body.Actor) c.body.Actor.AnimalAction(c.charge>0,c.diving,dt);
        c.body.PrepareRig(dt,vs,c.skippedMovement,includeTravel:step>0);
        if(c.rifle!=null && c.mount?.Ready==true && !c.body.Actor.WeaponHidden)
            c.mount.ResolvePose(c.body,dt,vs,2);
        c.poseDelay=0;
        c.skippedMovement=default;
    }

    internal void Connect(VoxelWorld w,MaterialRegistry reg,CellOperations operations,PlayerController player,
        BlockModel model,MaterialLibrary lib,Shooter shooter)
    {
        world=w; registry=reg; ops=operations; hero=player; human=model; library=lib;this.shooter=shooter;
        tissues=lib?lib.BodySnapshot():BodyMaterials.Default;
        opponents.Clear();
        opponents.Add(player);
    }

    static void Size(Creature c,float fraction=1)
    {
        c.profile=new CreatureProfile(c.kind,c.root);
        c.life=new ActorLife(new VitalSettings {maxHP=c.profile.health});
        if(fraction!=1) c.life.SetFraction(fraction);
        Stats(c);
    }

    BlockModel Shape(Species kind)
    {
        if(shapes.TryGetValue(kind,out var model)) return model;
        if(kind==Species.Human)
        {
            if(!human) return null;
            model=UnityEngine.Object.Instantiate(human);
            for(int i=0;i<model.blocks.Count;i++)
            {
                var block=model.blocks[i];
                // Цвет куртки и пятна заражения на голове. Модель героя остаётся общей для его оружия.
                if(block.materialId==10) block.materialId=18;
                if(block.min.y>=10 && block.materialId==8) block.materialId=block.min.x>=0?17:5;
                model.blocks[i]=block;
            }
            shapes.Add(kind,model);
            return model;
        }
        model=AnimalModel.Create(kind);
        tissues.Apply(model.library,false);
        shapes.Add(kind,model);
        return model;
    }

    bool Loaded(Vector3 position)
    {
        var p=Vector3Int.FloorToInt(position/vs);
        return world.In(p.x,p.y,p.z) && world.ContainsXZ(p.x-10,p.z-10) &&
            world.ContainsXZ(p.x+10,p.z+10) && world.chunkLoaded[world.ChunkOf(world.Idx(p.x,p.y,p.z))];
    }

    PlayerController CreateBody(Creature c,bool distant=false)
    {
        if(c.saved!=null && !CanKeepLook(c)) ReleaseLook(c);
        if(c.cachedGrowth!=null && c.saved!=null)c.Attach(c.cachedGrowth,vs);
#if UNITY_EDITOR
        long before=PerfStats.Now();
#endif
        var ready=TakeIncoming(c,out var grown);
        var source=ready!=null?FacingModel(c,updateGrip:true):Appearance(c);
        if(grown)source=GrownModel(c,source,grown);
        // Новый объект модели, но всё ещё тот же снимок роста без ран и правок.
        // CanKeepLook выше также проверяет цикл и сбрасывает устаревший кэш.
        if(ready==null && c.saved!=null && c.cachedTemplate!=null && source &&
           ReferenceEquals(c.cachedGrowth,c.anatomy) && ReferenceEquals(c.cachedBlocks,source.blocks))
            TissueBody.RegisterTemplate(source,c.cachedTemplate);
#if UNITY_EDITOR
        long shaped=PerfStats.Now();
#endif
        bool resident=c.Person && source && source.residentGrid;
        var saved=ready??RestoreLook(c);
        bool hiddenRig=distant && source && source.residentGrid && !c.legacyDamage && config?.voxelDamage==true;
        if(hiddenRig)saved=ContactSurfaces(source,saved);
        float unitSize=resident ? vs*ResidentLook.WorldScale*c.sizeFactor : vs*c.height/12;
        var body=new PlayerController(world,registry,source,unitSize,c.diameter,persistentLife:c.life,fitPlayer:!resident,
            savedSurfaces:saved,shared:sharedSurfaces,
            shareModel:!hiddenRig && !c.HasGrowth && c.side==0 && !c.dressed && c.life.substances.Empty)
            {species=c.kind,height=c.height*vs,radius=c.diameter*.5f*vs};
        if(body.Actor)body.Actor.poseGroup=this;
        if(body.Actor && !c.Person) body.Actor.transform.localScale=AnimalScale(c);
        if(!distant && shooter!=null) body.injury=(hit,loss)=>Wound(c,hit,loss);
#if UNITY_EDITOR
        long assembled=PerfStats.Now();
#endif
        BindGrowth(c,body);
        BindWounds(c,body,distant);
#if UNITY_EDITOR
        loadTrace?.AppendLine($"WAKE {c.kind} #{c.id} ready={(ready!=null)} shape={PerfStats.ToMs(shaped-before):F2} " +
            $"build={PerfStats.ToMs(assembled-shaped):F2} tissue={PerfStats.ToMs(PerfStats.Now()-assembled):F2}");
#endif
        return body;
    }

    // Для скрытого скелета нужны трансформы суставов и размеры частей
    // (их использует FallMotion). Поверхности с нулём вершин принадлежат
    // временному актёру и не могут попасть в общий кэш обычных моделей.
    static Dictionary<int,Mesh> ContactSurfaces(BlockModel model,Dictionary<int,Mesh> saved)
    {
        var basis=TissueBody.TemplateFor(model);
        var groups=basis==null?ResidentSurface.Group(model):null;
        if(basis==null && groups==null)return saved;
        saved??=new();
        saved.TryAdd(0,null);
        foreach(var part in model.parts)
        {
            int id=part.id;
            if(saved.ContainsKey(id))continue;
            Bounds bounds=default;
            if(basis!=null && basis.parts.TryGetValue(id,out var grid))bounds=grid.bounds;
            else if(groups!=null && (uint)id<groups.Length && groups[id].Count>0)
            {
                bounds=groups[id][0].Box;
                foreach(var b in groups[id])bounds.Encapsulate(b.Box);
            }
            saved.Add(id,bounds.size==Vector3.zero ? null :
                new Mesh {name=part.name,bounds=bounds,hideFlags=HideFlags.HideAndDontSave});
        }
        return saved;
    }

    // Уже подтверждённое пересечение дальнего меша. Контакт и скорость
    // передаются в клетках. Решаем попадание сразу, до смены окна и без
    // регистрации временной модели в active, соседях и отложенном залпе.
    internal bool HitDistant(Creature c,Vector3 contact,Vector3 velocity,GunRound round)
    {
        if(c==null || c.body!=null || c.fallen!=null || c.returnCycle!=0 || !c.Alive ||
           Processing || !all.Contains(c) || velocity==default)return false;
        var body=CreateBody(c,distant:true);
        try
        {
            body.SetHiddenFromPlayer(true);
            body.pos=c.position;
            var facing=c.facing==default ? Quaternion.Euler(0,(c.id*71)%360,0) : Quaternion.LookRotation(c.facing);
            body.Visual.SetPositionAndRotation(body.Actor ? c.position : body.Bounds.center,facing);
            body.Actor?.grown?.PoseChanged();
            var point=contact*vs;
            var direction=velocity.normalized;
            var tissue=c.life.tissue;
            TissueShot shape=default;
            if(tissue!=null && tissue.Alive)
            {
                tissue.PoseChanged();
                point=DistantContact(tissue,point,direction);
                if(round.size>0 && round.power>0)
                    shape=TissueShot.Cube(point/vs,Quaternion.LookRotation(direction),direction,vs,
                        round.size,round.power,round.tissueMultiplier>0?round.tissueMultiplier:1);
            }
            var transfer=velocity*((2.4f/160)/Mathf.Max(.15f,c.mass));
            ActorCombat.HitByRound(c.life,registry.surfaces,round,round.materialId,round.effect,point,
                transfer,shape:shape);
            if(c.life.Dead)Death(c,body);
            return true;
        }
        finally
        {
            if(c.fallen!=null)c.fallen.Unload();
            else body.Dispose();
            // Сохраняются c.life, c.scars и разрывы связей. Импульс уже
            // попал в снимок падения, при новом Wake повторять его нельзя.
            c.life.impulse=default;
            c.life.NextMotion(1);
            FreeAltered(c);
            c.UnloadGrowth();
            ReleaseLook(c);
            c.life.localProtection=null;
            c.life.tissue=null;
        }
    }

    // Поза рук и ног у дальней модели упрощена. Сначала ищем пересечение
    // вдоль траектории, а если луч прошёл через зазор — ближайшую живую
    // ячейку. Удалённые части и пустые страницы в этом поиске не участвуют.
    static Vector3 DistantContact(TissueBody tissue,Vector3 point,Vector3 axis)
    {
        float reach=tissue.Outside.size.magnitude;
        var ray=new Ray(point-axis*reach,axis);
        float distance=2*reach;
        if(tissue.Raycast(ray,ref distance,out _))return ray.GetPoint(distance+.0001f);
        float best=float.PositiveInfinity;
        var nearest=point;
        foreach(var pair in tissue.actor.Surfaces)
        {
            if(!pair.Value || !pair.Value.gameObject.activeSelf ||
               !tissue.parts.TryGetValue(pair.Key,out var grid) || !grid.Available)continue;
            var frame=pair.Value.transform.localToWorldMatrix;
            if(TissueBody.Enclose(frame,grid.bounds).SqrDistance(point)>=best)continue;
            for(int i=0;i<grid.pages.Length;i++)
            {
                var page=grid.pages[i];
                if(page==null)continue;
                var origin=(Vector3)grid.Origin(i);
                var bounds=new Bounds((origin+Vector3.one*4)/16,Vector3.one*.5f);
                if(TissueBody.Enclose(frame,bounds).SqrDistance(point)>=best)continue;
                for(int j=0;j<page.Length;j++)
                {
                    if(page[j]==0)continue;
                    var p=frame.MultiplyPoint3x4((origin+TissueBody.Grid.Position(j)+Vector3.one*.5f)/16);
                    float d=(p-point).sqrMagnitude;
                    if(d>=best)continue;
                    best=d;
                    nearest=p;
                }
            }
        }
        return nearest;
    }

    Vector3 AnimalScale(Creature c) => AnimalModel.Scale(c.profile,Shape(c.kind));

    void Wake(Creature c)
    {
        long start=PerfStats.Now();
        try { WakeBody(c); }
        finally { PerfStats.wakeTicks+=PerfStats.Now()-start; }
    }

    bool OccupiedByActor(Creature c,Vector3 at,float radius,float height)
    {
        bool Occupied(PlayerController other)
        {
            var delta=at-other.pos;
            float reach=radius+other.radius;
            return delta.y<other.height && delta.y> -height && delta.x*delta.x+delta.z*delta.z<reach*reach;
        }
        if(Occupied(hero))return true;
        foreach(var other in Near(at,radius+neighbors.widest))
            if(other!=c && Occupied(other.body))return true;
        return false;
    }

    void WakeBody(Creature c)
    {
        if(c.returnCycle>0)return;
        bool returning=c.returnCycle<0;
        // Среди потомков в одной точке может не оказаться свободного места.
        // Сначала проверяем тот же объём, что и при ходьбе, затем создаём модель.
        float radius=c.diameter*.5f*vs,height=c.height*vs;
        if(c.burialSize.x>0)
        {
            radius=Mathf.Min(radius,c.burialSize.x);
            height=Mathf.Min(height,c.burialSize.y);
        }
        // При повторном входе в окно предпочтительна последняя позиция.
        for(int i=0;i<(returning?1:97);i++)
        {
            float angle=i*Mathf.PI/4;
            int r=(i+7)/8;
            var at=c.position+new Vector3(Mathf.Round(Mathf.Cos(angle)*r),0,Mathf.Round(Mathf.Sin(angle)*r))*vs;
            if(OccupiedByActor(c,at,radius,height) ||
                PlayerController.Blocked(world,registry,at,vs,radius,height,out _))continue;
            if(c.growing>0 && !Clear(c.birth+Vector3.up*height*.5f,at+Vector3.up*height*.5f)) continue;
            if(returning && sinking.Count!=0)AdvanceSinking(1,c.life);
            var body=CreateBody(c);
            body.pos=c.position=at;
            if(c.burialSize.x>0)FitGrowth(c,body,measure:true);
            if(returning)
            {
                c.returnCycle=0;
                c.burialRoll=clock.cycle;
                GroundWave(at,body.radius);
            }
            body.Step(0,0,vs,0,0,false);
            // До первого UpdateVisibility новый наблюдатель ещё не был в поле зрения героя.
            if(heroSight.range>0) body.SetHiddenFromPlayer(true);
            c.body=body;
            c.morale.hp=c.life.HP;
            c.observedDamage=c.life.HitVersion;
            c.morale.missing=c.missing;
            if(c.morale.asleepAt>0)
            {
                double start=Math.Max(c.morale.asleepAt,c.morale.quietSince+1);
                float quiet=(float)Math.Max(0,dangerTime-start);
                c.morale.fear=Mathf.Max(0,c.morale.fear-quiet*(Unsafe(c,c.position)?.5f:2));
                c.morale.asleepAt=0;
            }
            c.ClearPath();
            c.waypoint=at;
            c.idleSound=1.5f+(c.id%19)*.46f;
            if(clock!=null)
            {
                float elapsed=(float)(clock.elapsed-c.asleepSince);
                c.memory=Mathf.Max(0,c.memory-elapsed);
                if(fullRadius>=0)
                {
                    c.walkUntil=Mathf.Max(0,c.walkUntil-elapsed);
                    c.cooldown=Mathf.Max(0,c.cooldown-elapsed);
                    c.anger=Mathf.Max(0,c.anger-elapsed);
                }
            }
            c.think=0;
            c.rest=1+(c.id%9)*.35f;
            if(c.facing==default) c.facing=Quaternion.Euler(0,(c.id*71)%360,0)*Vector3.forward;
            if(body.Actor)
            {
                body.Visual.forward=c.facing;
                body.Actor.SeedPose(c.id);
            }
            c.contact=new ActorContact(body,world,ops,registry,vs);
            if(c.Person && body.Actor)
            {
                c.mount=new WeaponMount(body.Actor);
                c.mount.SetVisible(c.Weapon!=ToolKind.Fists);
                Pose(c,0,true);
            }
            active.Add(c);
            neighbors.Add(c);
            PerfStats.awakened++;
            return;
        }
    }

    void Sleep(int i,bool closing=false)
    {
        var c=active[i];
        c.Unroot();
        c.position=c.body.pos;
        if(c.fallen!=null) corpses.Add(c);
        else
        {
            bool keep=!closing && CanKeepLook(c) && c.body.Actor &&
                c.body.Actor.model==(c.HasGrowth?c.altered:c.dressed);
            if(keep) SaveLook(c);
            if(c.returnCycle>0 && c.body.Actor && !c.body.HiddenFromPlayer && Application.isPlaying)
                Sink(c.body);
            else c.body.Dispose();
            FreeAltered(c);
            c.UnloadGrowth();
            if(!keep) ReleaseLook(c);
        }
        c.body=null;c.mount=null;c.contact=null;
        c.life.localProtection=null;
        c.life.tissue=null;
        c.morale.asleepAt=dangerTime;
        c.drive=default;
        c.stagger=c.wounds.remaining=0;
        ForgetSight(c);
        c.decision=default;
        c.tactics=default;
        c.ward=null;
        c.taskHold=0;
        c.inCover=false;
        // Только узлы, найденные навигацией до выгрузки. Прямой курс
        // проверяет лишь первые шаги, по нему за краем окна идти нельзя.
        if(fullRadius<0 || !c.Alive || c.requested || c.passage.action!=Intent.Idle ||
            c.intent is not (Intent.Pursue or Intent.Investigate or Intent.Patrol or Intent.Return or Intent.Flee))
            c.ClearPath();
        c.cut=default;
        c.stuckDoor=null;
        c.jumpAxis=c.detour=default;
        c.avoidTime=c.doorDelay=0;
        c.poseDelay=c.poseInterval=c.decisionTime=c.decisionInterval=0;
        c.skippedMovement=default;
        c.requested=false;c.routeDelay=c.retry=c.tacticTime=c.shelterTime=c.progressTime=0;
        c.waypoint=c.position;
        c.lastTravel=c.asleepSince=clock?.elapsed??0;
        active.RemoveAt(i);
    }

    // Вызывается на редком такте населения. Вне окна остаются только
    // мировые координаты и уже пройденный поиском участок маршрута.
    void Travel(Creature c)
    {
        if(fullRadius<0 || clock==null) { c.path.Clear(); return; }
        double now=clock.elapsed;
        double until=now;
        if(c.intent is Intent.Pursue or Intent.Investigate)
            until=Math.Min(now,c.asleepSince+c.memory);
        else if(c.intent==Intent.Patrol)
            until=Math.Min(now,c.asleepSince+c.walkUntil);
        float distance=WalkSpeed(c)*(float)Math.Max(0,until-c.lastTravel);
        c.lastTravel=now;
        float radius=.5f*c.diameter*vs, height=c.height*vs;
        while(distance>0 && c.path.Count>0)
        {
            var node=c.path[^1];
            var delta=node-c.position;
            float length=delta.magnitude;
            // После отбрасывания первый узел может остаться далеко позади.
            if(Flat(delta).sqrMagnitude>9*vs*vs) { c.path.Clear(); break; }
            // При входе в загруженную полосу снова учитываем текущие
            // препятствия. В неизвестные колонки запросов не отправляем.
            var next=Vector3.MoveTowards(c.position,node,distance);
            if(!EscapePassage(c,c.position,next)) { c.path.Clear(); break; }
            if(world.ContainsXZ(Mathf.FloorToInt((next.x-radius)/vs),Mathf.FloorToInt((next.z-radius)/vs)) &&
               world.ContainsXZ(Mathf.FloorToInt((next.x+radius)/vs),Mathf.FloorToInt((next.z+radius)/vs)) &&
               PlayerController.Blocked(world,registry,next,vs,radius,height,out _))
            { c.path.Clear(); break; }
            c.position=next;
            if(delta.sqrMagnitude>.0001f) c.facing=Flat(delta).normalized;
            if(length>distance) break;
            distance-=length;
            c.path.RemoveAt(c.path.Count-1);
            if(Loaded(c.position)) break;
        }
        if(until<now) c.path.Clear();
        if(c.tool!=null) c.tool.position=c.position;
        if(c.rifle!=null) c.rifle.position=c.position;
    }

    void UnloadCorpse(int i)
    {
        var c=corpses[i];
        c.fallen.Unload();
        FreeAltered(c);
        c.UnloadGrowth();
        ReleaseLook(c);
        corpses.RemoveAt(i);
    }

    // Throttle only routine decisions. Perception, damage, physical steps,
    // movement and emitters always run on their own clocks.
    bool DecisionDue(Creature c,float dt)
    {
        c.decisionTime+=dt;
        if(fullRadius<0 || !c.body.Grounded || c.visible || c.memory>0 || c.morale.fleeing ||
            c.morale.fear>0 || c.morale.hp!=c.life.HP || c.morale.missing!=c.missing ||
            c.observedDamage!=c.life.HitVersion || c.body.Striking || c.stagger>0 || c.diving ||
            c.charge>0 || c.anger>0 || c.tactics.action!=Intent.Idle || c.body.FallVelocity.sqrMagnitude>.01f ||
            c.contact.Hazard || (c.position-hero.pos).sqrMagnitude<8*8)
        {
            c.decisionInterval=0;
            return true;
        }
        if(c.decisionTime<c.decisionInterval)return false;
        int band=DistanceBand(c);
        float period=!c.body.HiddenFromPlayer ? .05f : band==0 ? .1f : band==1 ? .2f : .3f;
        c.decisionInterval=c.decisionInterval==0 ? period*((c.id%17)+1)/17 : period;
        return true;
    }

    readonly List<BlockModelActor> poseBatch=new();
    int poseFrame=-1;
    Action<int> evaluatePose;
    void EvaluatePose(int i)=>poseBatch[i].EvaluatePose(true);

    // Начинаем с первого LateUpdate группы, когда закончены Update, выстрелы
    // и раскрытие видимости. Герой, маркеры и оружейные позы идут обычным путём.
    internal void BatchPoses()
    {
        if(poseFrame==Time.frameCount)return;
        poseFrame=Time.frameCount;
        if(active.Count<12 || !SimulationManager.ParallelEnabled)return;
        int workers=ParallelSwitch.FrameWorkers(SimulationManager.ThreadCount());
        if(workers<2)return;
        long start=PerfStats.Now();
        try
        {
            foreach(var c in active)
            {
                var actor=c.body?.Actor;
                if(actor && actor.CanBatch)poseBatch.Add(actor);
            }
            if(poseBatch.Count<12)return;
            foreach(var actor in poseBatch)actor.BeginBatch();
            frameOptions.MaxDegreeOfParallelism=Math.Min(workers,poseBatch.Count/4);
            Parallel.For(0,poseBatch.Count,frameOptions,evaluatePose??=EvaluatePose);
            foreach(var actor in poseBatch)actor.CommitPose();
            PerfStats.batchedPoses+=poseBatch.Count;
            PerfStats.poses+=poseBatch.Count;
            PerfStats.advanceTicks+=PerfStats.Now()-start;
        }
        finally { poseBatch.Clear(); }
    }

    readonly ParallelOptions frameOptions=new();
    Action<int> readContact;
    BodyManager contactBodies;
    float contactDelta;

    void ReadContact(int i)
    {
        var c=active[i];
        c.contact.Prepare(contactDelta,contactBodies);
        c.sightProbe=default;
        if(c.think>contactDelta || c.growing>0 || hero.life.Dead || opponents.Count!=1 || opponents[0]!=hero)return;
        var from=Eyes(c.body);
        var to=hero.Bounds.center;
        c.sightProbe=(true,from,to,SightLine.Trace(world,registry,vs,from,to,contactBodies,out _));
    }

    bool PrepareContacts(float dt)
    {
        if(active.Count<32 || !SimulationManager.ParallelEnabled)return false;
        int workers=ParallelSwitch.FrameWorkers(Math.Min(active.Count/16,SimulationManager.ThreadCount()));
        if(workers<2)return false;
        int due=0;
        foreach(var c in active)
            if((c.contact.Due(dt) || c.think<=dt) && ++due>=24)break;
        if(due<24)return false;
        contactDelta=dt;
        foreach(var c in active)if(c.contact.Due(dt) && c.life.tissue!=null)c.contact.CaptureReach();
        contactBodies=BodyManager.InWorld(world);
        frameOptions.MaxDegreeOfParallelism=workers;
        try { Parallel.For(0,active.Count,frameOptions,readContact??=ReadContact); }
        finally { contactBodies=null; }
        return true;
    }

    internal void Tick(float dt)
    {
        if(won || dt<=0) return;
        ref var sample=ref PerfStats.crowd;
        long phase=PerfStats.Now();
        woundMeshes.Draw(2);
        long now=PerfStats.Now();
        sample.skin=now-phase;
        phase=now;
        dangerTime+=dt;
        diveDelay-=Mathf.Min(.05f,dt);
        foreach(var c in active)
            if(!c.retired && c.life.Dead && c.fallen==null)
            {
                long time=PerfStats.Now();
                Death(c);
                sample.deaths++;
                sample.Slowest(PerfStats.Now()-time,c.id,"смерть");
            }
        now=PerfStats.Now();sample.death=now-phase;phase=now;
        for(int i=active.Count-1;i>=0;i--)
        {
            var c=active[i];
            if(!c.Alive || !Loaded(c.position)) Sleep(i);
            else if(growthEnabled && !hero.life.Dead)TryBurial(i);
        }
        now=PerfStats.Now();sample.sleep=now-phase;phase=now;
        for(int i=corpses.Count-1;i>=0;i--)
        {
            var c=corpses[i];
            if(!Loaded(c.position)) UnloadCorpse(i);
            else c.fallen.Step(dt);
        }
        now=PerfStats.Now();sample.fallen=now-phase;phase=now;
        if(!hero.life.Dead) TimeStep(dt);
        if(sinking.Count!=0)AdvanceSinking(Processing?1:dt);
        if(Processing)return;
        MoveFragments(dt);
        foreach(var c in active)if(c.resizing)ApplyShape(c);
        if(Run) Collect(dt);
        if(won) return;
        now=PerfStats.Now();sample.world=now-phase;phase=now;
        neighbors.Begin(active);
        refresh-=dt;
        shotTime-=dt;
        PrepareIncoming(refresh<=0);
        if(refresh<=0)
        {
            refresh=.3f;
            pendingWake.Clear();
            TrimLooks();
            CheckMeetings();
            GroundTools();
            foreach(var c in all)
            {
                if(c.body!=null)
                {
                    if(c.burialSize.x>0)FitGrowth(c,c.body);
                    continue;
                }
                if(c.returnCycle>0 || c.fallen?.Visible==true)continue;
                if(!Loaded(c.position))
                {
                    if(c.returnCycle<0 || !c.Alive || c.path.Count==0 || hero.life.Dead) continue;
                    Travel(c);
                    if(!Loaded(c.position)) continue;
                }
                if(c.Alive)
                {
                    if(c.returnCycle==0 && CanDeferWake(c))pendingWake.Enqueue(c);
                    else {Sober(c);Wake(c);}
                }
                else if(c.fallen!=null)
                {
                    c.fallen.Attach(CreateBody(c));
                    corpses.Add(c);
                }
            }
        }
        WakeBackground();
        ProcessRoutes();
        // Сначала общее состояние на начало шага. Соседи видят один и тот
        // же состав группы до перемещения, выстрелов и подбора оружия.
        long contactStart=PerfStats.Now();
        sample.route=contactStart-phase;
        bool prepared=PrepareContacts(dt);
        foreach(var c in active)
        {
            long begin=PerfStats.Now();
            prepared &= c.contact.Update(dt,prepared);
            if(c.Alive && !hero.life.Dead && c.growing<=0) Sense(c,dt,prepared);
            sample.Slowest(PerfStats.Now()-begin,c.id,"контакт и восприятие");
        }
        long decisionStart=PerfStats.Now();
        sample.contact=decisionStart-contactStart;
        PerfStats.contactTicks+=sample.contact;
        if(!hero.life.Dead)
        {
            CheckLamp(dt);
            DeliverPanic();
            foreach(var c in active)
            {
                c.decisionDue=c.Alive && c.growing<=0 && DecisionDue(c,dt);
                if(!c.decisionDue)continue;
                Sober(c);
                if(c.company!=0) CountCompany(c);
                else c.friends=0;
                UpdateMorale(c,c.decisionTime);
            }
            batchEscape=true;
            foreach(var c in active)
                if(c.Alive && c.growing<=0 && c.decisionDue)
                {
                    ChooseTactic(c,c.decisionTime);
                    c.decisionTime=0;
                }
            ProcessEscapes();
        }
        sample.decision=PerfStats.Now()-decisionStart;
        PerfStats.decisionTicks+=sample.decision;
        for(int index=0;index<active.Count;index++)
        {
            var c=active[index];
            if(!c.Alive || hero.life.Dead) continue;
            if(c.growing>0 && c.body.Actor)
            {
                c.growing=Mathf.Max(0,c.growing-dt);
                float t=1-c.growing/1.25f;
                if(c.altered && Mathf.FloorToInt(4*t)!=c.growthStage)
                {
                    Regrow(c,FacingModel(c));
                    c.body.Actor.Rebuild();
                    BindWounds(c,c.body);
                    c.mount?.SetVisible(c.Weapon!=ToolKind.Fists);
                }
                c.body.Actor.transform.position=Vector3.Lerp(c.birth,c.body.pos,Mathf.SmoothStep(0,1,t*3));
                continue;
            }
            long growthStart=PerfStats.Now();
            Practice(c,dt);
            Emit(c,dt,false);
            world.sound?.Idle(c,dt);
            var before=c.intent;
            Vector3 start=c.position;
            long behaviorStart=PerfStats.Now();
            PerfStats.growthTicks+=behaviorStart-growthStart;
            sample.growth+=behaviorStart-growthStart;
            sample.Slowest(behaviorStart-growthStart,c.id,"физиология");
            c.body.landingSpeed=0;
            Behave(c,dt);
            if(c.body.landingSpeed>0 && c.Alive)c.TryFracture(c.body.landingSpeed,vs);
            long poseStart=PerfStats.Now();
            PerfStats.behaviorTicks+=poseStart-behaviorStart;
            sample.behavior+=poseStart-behaviorStart;
            sample.Slowest(poseStart-behaviorStart,c.id,"поведение");
            Animate(c,start,dt);
            long poseTicks=PerfStats.Now()-poseStart;
            PerfStats.poseTicks+=poseTicks;
            sample.pose+=poseTicks;
            sample.Slowest(poseTicks,c.id,"поза");
            c.position=c.body.pos;
            neighbors.Move(c,index);
            if(c.tool!=null) c.tool.position=c.position;
            if(before!=c.intent) c.decision.cause=Transition(c,before);
            debug?.Record(c,before,start,dt);
        }
        neighbors.enabled=false;
    }

    public void Dispose()
    {
        DisposeAnchors();
        AdvanceSinking(1);
        foreach(var f in fragments)f.Hide();
        fragments.Clear();
        SaveGrowth();
        EndGrowth();
        while(active.Count>0) Sleep(active.Count-1,closing:true);
        while(corpses.Count>0) UnloadCorpse(corpses.Count-1);
        foreach(var shape in shapes.Values)
        {
            if(shape.rig?.Animal==true) ResidentModel.Release(shape);
            else UnityEngine.Object.Destroy(shape);
        }
        shapes.Clear();
        ClearIncoming();
        ReleaseLooks();
        foreach(var obj in looseModels.Values) UnityEngine.Object.Destroy(obj);
        looseModels.Clear();
        foreach(var record in tabletop.Values)
        {
            UnityEngine.Object.Destroy(record.view);
            UnityEngine.Object.Destroy(record.model);
        }
        tabletop.Clear();
        foreach(var model in toolModels.Values) UnityEngine.Object.Destroy(model);
        toolModels.Clear();
    }
}
