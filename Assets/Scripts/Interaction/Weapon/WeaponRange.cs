using UnityEngine;

// Отдельная сетка. Из активной сцены читаем только библиотеку и реестр правил.
internal sealed class WeaponRange : System.IDisposable
{
    internal enum Target { Dummy, Armor, Hull, Timber, Pool, Stone }
    internal readonly VoxelWorld world=new(96,32,32);
    internal readonly FreeParticles particles;
    internal readonly Projectiles shots;
    internal readonly Target mode;
    internal readonly Shotgun gun;
    internal ActorLife Life=>combat.Enemy?.life;
    internal Vector3 TargetPosition=>combat.Enemy.pos/.25f;
    readonly ActorCombat combat;
    readonly PlayerController observer;
    readonly MaterialLibrary lib;
    readonly MaterialRegistry reg;
    readonly SimulationManager sim;
    readonly Color32[] pixels=new Color32[96*32];
    readonly Vector3 muzzle=new(7.5f,10.5f,16.5f);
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
    internal bool pair;

    internal WeaponRange(MaterialLibrary lib,MaterialRegistry reg,RunLoadout build,RunParts parts,Target mode)
    {
        var original=Random.state;
        Random.InitState(777);
        rangeRandom=Random.state;
        Random.state=original;
        this.lib=lib;
        this.reg=reg;
        this.mode=mode;
        gun=new Shotgun(lib,reg);
        build.Copy().Install(parts,gun);
        var ops=new CellOperations(world){previewOnly=true};
        ops.SetKinds(reg.kind);
        sim=new SimulationManager(new SimContext(world,ops,reg,new SimRandom(777)));
        sim.stepsPerSecond=Mathf.Max(1,reg.StepsPerSecond);
        particles=new FreeParticles(world,ops,reg,4096);
        particles.SetLibrary(lib);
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

    internal bool Shoot()
    {
        var original=Random.state;
        Random.state=rangeRandom;
        try { return Fire(); }
        finally {rangeRandom=Random.state;Random.state=original;}
    }

    bool Fire()
    {
        bool marked=gun.Next==1 && gun.mark.HasValue;
        var point=marked ? gun.mark.Value : gun.Next==1 && gun.relic==GunRelic.Exchange ? secondAim : aim;
        if(!gun.Fire(out var shot)) return false;
        shots.ActivateRemote();
        for(int i=0;i<shot.Count;i++)
        {
            var r=shot.Branch(i);
            if(marked) r.guided=true;
            var end=muzzle+Vector3.forward*((shot.Muzzle(i)-.5f)*.65f);
            Shooter.Launch(shots,shot,i,r,end-Vector3.right*4,end,point,Vector3.right,true,Vector2.zero);
        }
        ShotsFired++;
        dirty=true;
        return true;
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
            gun.Tick(h);
            if(pair && gun.Next==1 && Fire()) pair=false;
            shots.Step(h);
            particles.Step(h);
            cellTime+=h;
            if(cellTime>=1/sim.stepsPerSecond)
            {
                sim.Step();
                cellTime-=1/sim.stepsPerSecond;
            }
            combat.ResolveBlasts();
            if(world.rangeBodies && combat.Enemy!=null) combat.Enemy.Step(h,0,.25f,0,0,false);
            combat.SampleTarget(h);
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
        if(Life!=null)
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
        for(int i=0;i<6;i++) Dot(muzzle-Vector3.right*i,Color.white);
        texture.SetPixels32(pixels);
        texture.Apply(false);
        return texture;
    }
    bool top;
    public void Dispose()
    {
        shots.Dispose();
        particles.Dispose();
        combat.Clear();
        observer.Dispose();
        if(texture) Object.Destroy(texture);
    }
}

public partial class Projectiles
{
    internal bool Visible(int i)=>a[i].launched;
    internal Vector3 Position(int i)=>a[i].pos;
    internal float Charge(int i)=>a[i].round.volume;
}
public partial class FreeParticles
{
    internal Vector3 Position(int i)=>new(px[i],py[i],pz[i]);
    internal byte Substance(int i)=>pmat[i];
}
