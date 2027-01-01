using UnityEngine;

// Отдельная сетка. Из активной сцены читаем только библиотеку и реестр правил.
internal sealed partial class WeaponRange : System.IDisposable
{
    internal enum Target { Dummy, Armor, Hull, Timber, Pool, Stone, Resident, Glass }
    internal const float Unit=.25f;
    readonly BlockModel resident;
    internal TissueBody Tissue=>Life?.tissue;
    internal int Missing {get;private set;}
    internal string Injury {get;private set;}
    internal readonly VoxelWorld world=new(96,32,32);
    internal readonly FreeParticles particles;
    internal readonly Projectiles shots;
    internal readonly Target mode;
    internal readonly Shotgun gun;
    internal NodeWeapon Nodes {get;private set;}
    internal NodeWeapon BeforeTrigger {get;private set;}
    internal void UseNodes(NodeWeapon snapshot,bool replay=false)
    {
        Nodes=snapshot.Preview(0,null,replay);
        Nodes.currentAim=()=>(muzzle,aim);
        Nodes.launch=p=>shots.LaunchGraph(Nodes,p,muzzle,aim);
    }
    internal ActorLife Life=>combat.Enemy?.life;
    internal Vector3 TargetPosition=>combat.Enemy.pos/.25f;
    readonly ActorCombat combat;
    readonly PlayerController observer;
    readonly MaterialLibrary lib;
    readonly MaterialRegistry reg;
    readonly SimulationManager sim;
    readonly Color32[] pixels=new Color32[96*32];
    internal readonly Vector3[] ports=new Vector3[3];
    internal Vector3 lengths=Vector3.one*4,pivot=Vector3.back*4;
    internal Quaternion breakAngle=Quaternion.Euler(32,0,0);
    internal readonly Vector3 muzzle=new(7.5f,10.5f,16.5f);
    internal Vector3 aim=new(67.5f,10.5f,16.5f);
    internal Vector3 secondAim=new(67.5f,21.5f,16.5f);
    internal void AimAt(float x,float y,bool overhead,bool second)
    {
        ref var point=ref (second ? ref secondAim : ref aim);
        point.x=Mathf.Clamp(Mathf.Floor(x*96),8,95)+.5f;
        float offset=Mathf.Clamp(Mathf.Floor(y*32),0,31)+.5f;
        if(overhead) point.z=offset;
        else point.y=offset;
        dirty=true;
    }
    Texture2D texture;
    float elapsed,cellTime;
    Random.State rangeRandom;
    bool dirty=true;
    internal float TimePassed {get; private set;}
    internal int Hits {get;private set;}
    internal int ShotsFired {get;private set;}
    internal int WallDamage=>particles.dmg[world.Idx(66,10,16)];
    internal bool Breached=>world.g[world.Idx(66,10,16)]==0;
    internal bool pair,useSpread,eject;

    static Shotgun FromBuild(MaterialLibrary lib,MaterialRegistry reg,RunLoadout build,RunParts parts)
    {
        var gun=new Shotgun(lib,reg);
        build.Copy().Install(parts,gun);
        return gun;
    }

    internal WeaponRange(MaterialLibrary lib,MaterialRegistry reg,RunLoadout build,RunParts parts,Target mode)
        :this(lib,reg,FromBuild(lib,reg,build,parts),mode,0) {}

    internal WeaponRange(MaterialLibrary lib,MaterialRegistry reg,Shotgun source,Target mode,int first)
    {
        var original=Random.state;
        Random.InitState(777);
        rangeRandom=Random.state;
        Random.state=original;
        this.lib=lib;
        this.reg=reg;
        this.mode=mode;
        gun=source.RangeCopy(first);
        for(int i=0;i<gun.Muzzles;i++)ports[i]=Vector3.right*((i-(gun.Muzzles-1)*.5f)*.65f);
        var ops=new CellOperations(world){previewOnly=true};
        ops.SetKinds(reg.kind);
        sim=new SimulationManager(new SimContext(world,ops,reg,new SimRandom(777)));
        sim.stepsPerSecond=Mathf.Max(1,reg.StepsPerSecond);
        particles=new FreeParticles(world,ops,reg,4096);
        particles.SetLibrary(lib);
        particles.returnDebrisToWorld=true;
        sim.SetParticles(particles);
        observer=PlayerController.Stationary(world,reg,Vector3.one*-100);
        combat=new ActorCombat(world,ops,reg,.25f,observer,null,new VitalSettings());
        particles.combat=combat;
        if(mode is Target.Dummy or Target.Armor)
        {
            var dummy=PlayerController.Stationary(world,reg,new Vector3(67.5f,4,16.5f)*.25f);
            dummy.life.settings.physical=mode==Target.Armor ? .25f : 0;
            combat.AttachTarget(dummy);
        }
        shots=new Projectiles(world,reg,particles,ops,lib){owner=gun,ownerPosition=muzzle,hitActor=()=>Hits++};
        combat.effects=shots;
        if(mode==Target.Resident)
        {
            // Изолированная мишень вблизи. Та же модель и размеры, что у жителя
            // деревни. Её геометрию проецируем только в окно мастерской.
            var look=ResidentLook.Generate(777,1,ResidentLook.Build.М3,45);
            resident=ResidentModel.Create(look);
            lib.BodySnapshot().Apply(resident.library,true);
            var body=new PlayerController(world,reg,resident,Unit*ResidentLook.WorldScale,5,fitPlayer:false)
            {
                pos=new Vector3(22.5f,4,16.5f)*Unit,
                height=look.HeightCells()*Unit
            };
            body.Visual.position=body.pos;
            foreach(var r in body.Visual.GetComponentsInChildren<Renderer>()) r.enabled=false;
            body.Actor.WeaponHidden=true;
            body.Actor.PrepareRig(.2f,Vector3.zero,true,false,0,null);
            body.Actor.Apply();
            combat.AttachTarget(body);
            var grid=TissueBody.Create(resident,true,new BodyScars(),body.Actor);
            body.life.BindTissue(grid);
            body.Actor.tissue=grid;
            grid.onResolved=OnWound;
            // Целимся в ось предплечья. Центр габаритов сетки смещается
            // относительно кости из-за формы мышц и одежды.
            var elbow=body.Actor.Joint((int)ResidentLimbs.Joint.LeftElbow);
            var wrist=body.Actor.Joint((int)ResidentLimbs.Joint.LeftWrist);
            aim=(elbow.position+wrist.position)*(.5f/Unit);
        }
        if(mode==Target.Glass)
        {
            world.panes=new WindowPanes(world,new[]{new BoundsInt(66,4,5,1,18,23)});
            world.panes.Refresh();
        }
        byte stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        byte wood=(byte)Mathf.Max(0,lib.materials.FindIndex(m=>m.name=="Wood"));
        for(int z=0;z<world.sz;z++)
        for(int x=0;x<world.sx;x++)
        {
            ops.Create(world.Idx(x,3,z),stone);
            if(mode==Target.Pool && x>=60 && x<=80)
            {
                for(int y=4;y<13;y++) ops.Create(world.Idx(x,y,z),x==80 ? stone : reg.surfaces.water,1);
            }
            if(x<66 || x>(mode==Target.Stone?85:68) || z<5 || z>27 || mode is not (Target.Hull or Target.Timber or Target.Stone)) continue;
            for(int y=4;y<23;y++) ops.Create(world.Idx(x,y,z),mode==Target.Hull ? particles.hull : mode==Target.Stone ? stone : wood);
        }
    }

    // В окне полигона один кадр содержит до нескольких шагов попадания.
    // Общую сетку ран обновляем один раз за кадр, в том числе на паузе.
    TissueBody.Visuals wounds;
    internal void QueueRangeWounds()
    {
        if(resident)wounds??=new TissueBody.Visuals();
    }

    internal bool DrawWounds()
    {
        if(wounds==null || wounds.Count==0)return false;
        wounds.Draw(2);
        return true;
    }

    void OnWound(TissueBody body,ActorHit hit)
    {
        shots.TissueBlood(body,hit,Unit);
        shots.ThrowTissue(body,hit,Unit);
        foreach(int id in body.lostParts)if(id<32)Missing|=1<<id;
        if(wounds==null)body.RefreshAll();
        else wounds.Schedule(body,show:true);
        Injury=!body.Alive?"Погиб":body.Pace==0?"Обездвижен":!body.CanWalk?"Ползёт":
            body.Hands==0?"Нет хвата":body.Hands==1?"Один хват":"Ранен";
    }

    internal bool Shoot(int triggers=0)
    {
        var original=Random.state;
        Random.state=rangeRandom;
        try { return Fire(triggers); }
        finally {rangeRandom=Random.state;Random.state=original;}
    }

    bool Fire(int triggers=0)
    {
        if(Nodes!=null)
        {
            if(Nodes.Busy || Nodes.Next<0)return false;
            BeforeTrigger=Nodes.Preview(0,null,true);
            if(!Nodes.Pull())return false;
            ShotsFired++;
            dirty=true;
            return true;
        }
        if(source!=RangeCatalog.Source.Player)return FireSample();
        bool marked=gun.mark.HasValue;
        bool second=gun.Manual?gun.secondSide>=0:gun.Next==1;
        var point=marked ? gun.mark.Value : second && gun.relic==GunRelic.Exchange ? secondAim : aim;
        Shotgun.Shot shot,other=null;
        if(gun.Manual)
        {
            if(triggers==0)triggers=1<<gun.Next;
            if(!gun.FireBarrels(triggers,out shot,out other))return false;
        }
        else if(!gun.Fire(out shot))return false;
        shots.ActivateRemote();
        combat.BeginShots();
        try
        {
            if(shot!=null)Send(shot,point);
            if(other!=null)Send(other,shot!=null && gun.relic==GunRelic.Exchange?secondAim:point);
        }
        finally {combat.FinishShots();}
        ShotsFired++;
        dirty=true;
        return true;

        void Send(Shotgun.Shot volley,Vector3 target)
        {
            Vector3 axis=(target-muzzle).normalized;
            var frame=Quaternion.LookRotation(axis);
            float deviation=useSpread?Shotgun.Deviation(volley.round,false):0;
            Vector2 common=volley.copies>1 && useSpread?Random.insideUnitCircle*deviation:Vector2.zero;
            for(int i=0;i<volley.Count;i++)
            {
                var r=volley.Branch(i);
                if(marked)r.guided=true;
                int barrel=volley.Muzzle(i);
                var end=muzzle+frame*ports[barrel];
                if(i<volley.muzzles)shots.MuzzleFlash(end,axis,r,barrel,copies:volley.copies);
                Vector2 spread=volley.copies>1 || !useSpread?common:Random.insideUnitCircle*deviation;
                Shooter.Launch(shots,volley,i,r,end-axis*lengths[barrel],end,target,axis,true,spread);
            }
        }
    }

    internal void Tick(float dt)
    {
        var original=Random.state;
        Random.state=rangeRandom;
        try { Advance(dt); }
        finally {rangeRandom=Random.state;Random.state=original;}
    }

    void Advance(float dt)
    {
        elapsed+=Mathf.Min(.1f,dt);
        const float h=1f/120;
        while(elapsed>=h)
        {
            elapsed-=h;
            TimePassed+=h;
            Nodes?.Step(h);
            int spent=gun.Spent;
            gun.Tick(h);
            if(gun.Manual && spent!=gun.Spent)Eject(spent);
            // Образец и метка записываются при контакте. При промахе тоже завершаем пару.
            if(pair && gun.Next==1 && gun.Recovery<=0 &&
                (gun.relic is not (GunRelic.Mark or GunRelic.Sample) || shots.Count==0 ||
                 gun.mark.HasValue || gun.sample!=0) && Fire())pair=false;
            if(eject && gun.Spent!=0 && gun.Recovery<=0 && gun.Remaining<=0)Reload();
            StepSample(h);
            shots.Step(h);
            particles.Step(h);
            cellTime+=h;
            if(cellTime>=1/sim.stepsPerSecond)
            {
                sim.Step();
                cellTime-=1/sim.stepsPerSecond;
            }
            combat.ResolveBlasts();
            var before=Life?.impactBody;
            combat.SampleTarget(h);
            if(Life!=null && Life.impactBody && Life.impactBody!=before)Hits++;
            if(world.rangeBodies && combat.Enemy!=null && !Life.Dead) combat.Enemy.Step(h,0,.25f,0,0,false);
            if(resident)
            {
                if(Life.Dead) combat.Enemy.StepDeath(h,Unit,shots);
                else combat.Enemy.Actor.Advance(h);
            }
            dirty=true;
        }
    }

    internal Texture2D View(bool overhead)
    {
        if(!texture) texture=new Texture2D(96,32,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
        if(!dirty && overhead==top) return texture;
        dirty=false;
        top=overhead;
        Color32 dark=new(17,32,39,255);
        Color32 grid=new(25,46,51,255);
        Color32 Tint(byte id)
        {
            var c=lib.materials[id].color;
            c.a=1;
            return c;
        }
        for(int y=0;y<32;y++)
        for(int x=0;x<96;x++)
        {
            Color32 color=x%8==0 || y%8==0 ? grid : dark;
            // На сплошной стене проекция скрывает канал за соседними слоями.
            bool slice=mode==Target.Stone && x>=66 && x<=85;
            for(int d=slice ? 0 : 31;d>=(top && !slice ? 4 : 0);d--)
            {
                int i=top ? world.Idx(x,slice ? (int)aim.y : d,y) :
                    world.Idx(x,y,slice ? (int)aim.z : 16+(d%2==0 ? d/2 : -1-d/2));
                byte id=world.g[i];
                if(id==0) continue;
                color=Tint(id);
                if(particles.dmg[i]>0) color=Color.Lerp(color,Color.red,particles.dmg[i]/255f);
                if(top) break;
            }
            pixels[y*96+x]=color;
        }
        void Dot(Vector3 p,Color32 color)
        {
            int x=Mathf.FloorToInt(p.x),y=Mathf.FloorToInt(top ? p.z : p.y);
            if(x>=0 && x<96 && y>=0 && y<32) pixels[y*96+x]=color;
        }
        if(resident)
        {
            foreach(var pair in combat.Enemy.Actor.Surfaces)
            {
                var part=pair.Value;
                if(!part.gameObject.activeSelf)continue;
                var color=pair.Key switch
                {
                    5 or 12 or 13=>new Color32(246,192,139,255),
                    1 or 2 or 6 or 7 or 8 or 9=>new Color32(86,123,155,255),
                    _=>new Color32(209,112,68,255)
                };
                var matrix=Matrix4x4.Scale(Vector3.one/Unit)*part.transform.localToWorldMatrix;
                BodyPart(part.sharedMesh.bounds,matrix,Life.Dead ? (Color32)Color.gray : color);
            }
            shots.RangeLimbs(BodyPart);
        }
        else if(Life!=null)
        {
            var tint=Life.Dead ? Color.gray : mode==Target.Armor ? Color.cyan : new Color(1,.54f,.27f);
            var target=TargetPosition;
            for(int y=top ? -2 : 0;y<(top ? 3 : 12);y++)
            for(int x=-2;x<=2;x++) Dot(target+Vector3.right*x+(top ? Vector3.forward : Vector3.up)*y,tint);
        }
        if(world.rangeBodies) world.rangeBodies.DrawRange((p,id)=>Dot(p,Color.Lerp(Tint(id),Color.cyan,.42f)));
        for(int i=0;i<particles.count;i++)
        {
            Color32 glow=particles.FragmentLight(i);
            Dot(particles.Position(i),glow.a>0?glow:Tint(particles.Substance(i)));
        }
        var fx=shots.Effects;
        for(int i=0;i<fx.trailCount;i++)
        {
            ref var m=ref fx.trails[i];
            Dot(m.position,Color.Lerp(m.color,dark,m.age/m.lifetime));
        }
        for(int i=0;i<shots.Count;i++) if(shots.Visible(i)) Dot(shots.Position(i),shots.PreviewTint(i));
        if(Nodes!=null)shots.GraphDots(Dot);
        for(int i=0;i<6;i++) Dot(muzzle-Vector3.right*i,Color.white);
        texture.SetPixels32(pixels);
        texture.Apply(false);
        return texture;

        void BodyPart(Bounds bounds,Matrix4x4 matrix,Color32 color)
        {
            // Упрощённая проекция тех же объёмов, которые проверяет попадание.
            var lo=bounds.min;
            var n=Vector3Int.CeilToInt(bounds.size*2);
            for(int x=0;x<=n.x;x++)
            for(int y=0;y<=n.y;y++)
            for(int z=0;z<=n.z;z++)
            {
                var p=Vector3.Min(bounds.max,lo+new Vector3(x,y,z)*.5f);
                Dot(matrix.MultiplyPoint3x4(p),color);
            }
        }
    }
    bool top;
    public void Dispose()
    {
        wounds=null;
        shots.Dispose();
        particles.Dispose();
        combat.Clear();
        ResidentModel.Release(resident);
        observer.Dispose();
        if(texture) Object.Destroy(texture);
    }
}

public partial class Projectiles
{
    internal void RangeLimbs(System.Action<Bounds,Matrix4x4,Color32> part)
    {
        for(int i=0;i<limbCount;i++)
        {
            ref var l=ref limbs[i];
            part(l.bounds,Matrix4x4.TRS(l.p,l.q,Vector3.one),new Color32(235,143,87,255));
        }
    }
    internal bool Visible(int i)=>a[i].launched;
    internal Vector3 Position(int i)=>a[i].pos;
    internal float Charge(int i)=>a[i].round.volume;
}
public partial class FreeParticles
{
    internal Vector3 Position(int i)=>new(px[i],py[i],pz[i]);
    internal Vector3 Velocity(int i)=>new(vx[i],vy[i],vz[i]);
    internal byte Substance(int i)=>pmat[i];
}
