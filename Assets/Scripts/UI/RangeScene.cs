using UnityEngine;
using UnityEngine.Rendering;
using Target=WeaponRange.Target;
using Source=RangeCatalog.Source;

// Общая камера стенда видит только вызовы отрисовки его собственной симуляции.
internal sealed partial class DebrisRange
{
    const float Unit=WeaponRange.Unit;
    enum Tab { Build, Effects, Debris }
    enum View { Scene, Side, Top }
    Tab tab=Tab.Debris;
    View projection;
    readonly MaterialLibrary library;
    readonly MaterialRegistry registry;
    Shotgun build;
    WeaponPreview weaponModel;
    Material modelSurface;
    MaterialPropertyBlock residentPose;
    Matrix4x4[] joints;
    internal void SetModel(BlockModel model)
    {
        if(!model)return;
        weaponModel=new WeaponPreview(model,library,registry);
        weaponModel.SetMuzzles(bench);
    }
    int first;
    RangeCatalog catalog;
    RangeCatalog.Item sample;
    byte basis,coating;
    internal WeaponRange bench {get;private set;}
    Target targetMode=Target.Timber;
    float azimuth=45,elevation=19,magnification=1;
    bool closeUp,resetTarget,stepWeapon,repeat,load;
    int trigger=-1,lastTrigger,lastRound;
    bool doubleShot,lastPair;
    Vector3 firstPoint,secondPoint;
    internal bool ReturnRequested {get;private set;}
    internal bool CanEdit=true;
    NodeWeapon graphSource;
    internal void OpenGraph(Shotgun source,NodeWeapon snapshot)
    {
        graphSource=snapshot;
        targetMode=buildTarget=Target.Timber;
        OpenWeapon(source,0);
    }
    internal void OpenWeapon(Shotgun source,int start)
    {
        build=source?.RangeCopy(start)??new Shotgun(library,registry){handControl=true};
        first=build.Next;
        catalog=new RangeCatalog(library,registry);
        sample=catalog.pages[0][2];
        tab=source==null?Tab.Effects:Tab.Build;
        ResetWeapon();
    }

    internal void SelectSample(RangeCatalog.Item item)
    {
        sample=item;
        basis=0;coating=item.coating;
        targetMode=item.target;
        closeUp=false;
        ResetView();
        resetTarget=true;
    }

    void ResetView()
    {
        azimuth=closeUp?63:45;
        elevation=closeUp?16:19;
        magnification=1;
    }

    internal void ResetWeapon()
    {
        var playback=repeat?bench?.BeforeTrigger:null;
        bench?.Dispose();
        bool demo=tab==Tab.Effects;
        var source=demo?catalog.Build(sample,basis,coating):build;
        bench=new WeaponRange(library,registry,source,targetMode,demo?0:first);
        bench.QueueRangeWounds();
        if(!demo && graphSource!=null)bench.UseNodes(playback??graphSource,playback!=null);
        weaponModel?.Invalidate();
        weaponModel?.SetMuzzles(bench);
        bench.useSpread=true;
        bench.eject=demo && sample.eject;
        bench.source=demo?sample.source:Source.Player;
        bench.particles.motion=particles.motion;
        bench.particles.animateFragments=game.animateFragments;
        bench.particles.pixelVoxels=game.pixelVoxels;
        bench.particles.detailBudget=game.detailBudget;
        bench.particles.returnDebrisToWorld=game.returnDebrisToWorld;
        bench.particles.removalPercent=game.removalPercent;
        if(game.combat?.effects!=null)bench.shots.blood=game.combat.effects.blood;
        if(source.relic==GunRelic.Exchange)
        {
            bench.aim=new Vector3(66.5f,7.5f,9.5f);
            bench.secondAim=new Vector3(66.5f,20.5f,23.5f);
        }
        resetTarget=false;
        drawnTime=0;
        paused=false;
        dirty=true;
        if(!repeat)
        {
            lastTrigger=0;
            lastPair=false;
            firstPoint=bench.aim;
            secondPoint=bench.secondAim;
        }
    }

    internal void Reload()=>load=tab!=Tab.Debris;
    internal void RequestShot(int mask=0,bool pair=false)
    {
        trigger=mask;
        doubleShot=pair;
    }

    internal void StepWeapon(float dt)
    {
        if(resetTarget || repeat)ResetWeapon();
        if(repeat)
        {
            if(!bench.gun.Manual)bench.gun.SelectForRange(lastRound);
            bench.aim=firstPoint;
            bench.secondAim=secondPoint;
            RequestShot(lastTrigger,lastPair);
            repeat=false;
        }
        if(load)
        {
            bench.Reload();
            paused=false;
            load=false;
        }
        if(trigger>=0)
        {
            int mask=trigger;
            if(bench.gun.Manual && mask==0)mask=1<<bench.gun.Next;
            if(doubleShot){bench.gun.SelectForRange(0);mask=Shotgun.Left;}
            int index=bench.gun.Next;
            if(bench.Shoot(mask))
            {
                lastRound=index;lastTrigger=mask;lastPair=doubleShot;
                firstPoint=bench.aim;secondPoint=bench.secondAim;
                bench.pair=doubleShot;
                paused=false;
                dirty=true;
            }
            trigger=-1;
            doubleShot=false;
        }
        if(stepWeapon)paused=true;
        float elapsed=stepWeapon?Step:paused || Overlay?0:Mathf.Min(.1f,dt)*Speeds[speed];
        stepWeapon=false;
        if(elapsed>0){bench.Tick(elapsed);dirty=true;}
        if(bench.DrawWounds())dirty=true;
    }

    void TickWeapon(float dt)
    {
        StepWeapon(dt);
        if(dirty || !view || !view.IsCreated())RenderWeapon();
    }

    // Время вспышки следует часам стрельбища, в том числе при покадровом просмотре.
    float drawnTime;
    internal RenderTexture RenderWeapon()
    {
        PrepareView();
        if(!modelSurface)modelSurface=new Material(Resources.Load<Shader>("ResidentPreview"));
        var w=bench.world;
        var waves=bench.shots.Effects.waves;
        waves.Evaluate(Shrink,waveStrength);
        var victim=bench.Victim;
        var center=victim!=null?victim.Bounds.center/Unit:new Vector3(66,12,16);
        bool creature=bench.source is not (Source.Player or Source.Rifle or Source.Shield or Source.Pickup);
        if(creature)center.x-=9;
        float span=center.x-bench.muzzle.x;
        bool near=closeUp || creature;
        Vector3 focus=near?center-Vector3.right*3:Vector3.Lerp(bench.muzzle,center,.46f);
        float distance=near?(victim!=null?24:42):Mathf.Max(36,span*1.14f+12);
        Quaternion rotation=Quaternion.Euler(elevation,azimuth,0);
        camera.transform.SetPositionAndRotation((focus-rotation*Vector3.forward*(distance/magnification))*Unit,rotation);
        void Block(Vector3 p,Vector3 size,Color c)=>Box3(p*Unit,Quaternion.identity,size*Unit,c);
        void Cell(Vector3 pos,byte mat)
        {
            if(mat==0 || mat>=library.materials.Count)return;
            var def=library.materials[mat];
            Color color=def.color;
            color.a=Mathf.Clamp01(def.glow);
            var cell=Vector3Int.FloorToInt(pos);
            var size=Vector3.one;
            if(waves.TryCell(cell,out var pose)){pos+=pose.offset;size=pose.scale;}
            Box3(pos*Unit,Quaternion.identity,size*Unit,color,PixelPaint(cell,mat));
        }
        // Даже пол может разрушиться. Рисуем только оставшиеся отрезки.
        for(int z=0;z<w.sz;z++)
        {
            int from=0;
            for(int x=0;x<=w.sx;x++)
            {
                bool floor=x<w.sx && w.g[w.Idx(x,3,z)]==stone;
                ImpactWaves.Pose pose=default;
                if(floor && !waves.TryCell(new Vector3Int(x,3,z),out pose))continue;
                if(x>from)Block(new Vector3((from+x)*.5f,3.5f,z+.5f),new Vector3(x-from,1,1),new Color(.14f,.22f,.28f,-1));
                if(floor)Block(new Vector3(x+.5f,3.5f,z+.5f)+pose.offset,pose.scale,new Color(.14f,.22f,.28f,-1));
                else if(x<w.sx)Cell(new Vector3(x+.5f,3.5f,z+.5f),w.g[w.Idx(x,3,z)]);
                from=x+1;
            }
        }
        for(int x=0;x<w.sx;x++)
        for(int z=0;z<w.sz;z++)
        for(int y=4;y<w.sy;y++)
        {
            int i=w.Idx(x,y,z);
            byte mat=w.g[i];
            if(mat==0 || mat>=registry.n)continue;
            // Второй слой виден в зазорах между сжавшимися вокселями.
            if(!waves.AffectsChunk(w.ChunkOf(i)) && x>0 && x<w.sx-1 && z>0 && z<w.sz-1 && y>4 && y<w.sy-1 &&
                w.g[w.Idx(x-1,y,z)]!=0 && w.g[w.Idx(x+1,y,z)]!=0 &&
                w.g[w.Idx(x,y,z-1)]!=0 && w.g[w.Idx(x,y,z+1)]!=0 &&
                w.g[w.Idx(x,y-1,z)]!=0 && w.g[w.Idx(x,y+1,z)]!=0)continue;
            Cell(new Vector3(x+.5f,y+.5f,z+.5f),mat);
        }
        if(w.panes!=null)foreach(var pane in w.panes.active)
        {
            if(pane.broken)continue;
            var b=pane.VisibleBounds(w.sy);
            Block(b.center,b.size,new Color(.31f,.68f,.78f,.15f));
        }
        if(w.rangeBodies)w.rangeBodies.DrawRange((p,id,q,scale)=>
        {
            if(id==0 || id>=library.materials.Count)return;
            var def=library.materials[id];
            var color=def.color;
            color.a=Mathf.Clamp01(def.glow);
            Box3(p*Unit,q,scale*Unit,color);
        },waves);
        if(victim!=null)
        {
            if(victim.Actor)
            {
                // Тот же переход между суставами, что в игровом скине.
                // Матрицы позы относятся только к жителю, не к оружию.
                joints??=new Matrix4x4[512];
                residentPose??=new MaterialPropertyBlock();
                foreach(var pair in victim.Actor.Surfaces)
                    if(pair.Value && (uint)pair.Key<joints.Length)
                        joints[pair.Key]=pair.Value.transform.localToWorldMatrix;
                residentPose.SetMatrixArray("_ShellPose",joints);
                residentPose.SetFloat("_ShellMoving",1);
                foreach(var part in victim.Actor.Surfaces.Values)
                {
                    if(!part || !part.sharedMesh || !part.gameObject.activeSelf)continue;
                    Graphics.DrawMesh(part.sharedMesh,part.transform.localToWorldMatrix,modelSurface,
                        31,camera,0,residentPose,ShadowCastingMode.Off,false);
                }
            }
            else
            {
                Vector3 p=victim.Bounds.center/Unit;
                Vector3 size=victim.Bounds.size/Unit;
                var c=bench.Life.Dead?new Color(.21f,.27f,.32f,0):targetMode==Target.Armor?
                    new Color(.37f,.66f,.78f,0):new Color(.92f,.51f,.22f,0);
                if(bench.source==Source.Touch)
                {
                    c=Color.Lerp(c,library.materials[bench.Substance].color,bench.ContactAmount);
                    c.a=0;
                }
                Block(p-Vector3.up*size.y*.12f,new Vector3(size.x,size.y*.76f,size.z),c);
                Block(p+Vector3.up*size.y*.38f,new Vector3(size.x*.7f,size.y*.24f,size.z*.7f),c);
            }
        }
        for(int i=0;i<bench.particles.DetailCount;i++)
        {
            var p=bench.particles.DebrisPosition(i);
            if(p.y<4 || p.y>15 || !w.ContainsXZ((int)p.x,(int)p.z) || w.g[w.Idx((int)p.x,3,(int)p.z)]==0)continue;
            Block(new Vector3(p.x,4,p.z),new Vector3(1.38f,.01f,1.38f),
                new Color(0,0,0,-2-1/(1+Mathf.Max(0,p.y-4.5f)*.38f)));
        }
        Batch();
        var shots=bench.shots;
        shots.rangeCamera=camera;
        Vector3 axis=(bench.aim-bench.muzzle).normalized;
        var direction=Quaternion.LookRotation(axis);
        var kick=creature?Vector3.zero:shots.RangeKick(ref direction);
        var tip=bench.muzzle+kick;
        if(!creature && weaponModel?.DrawInRange(camera,modelSurface,bench.gun,tip,direction,Unit)!=true)
            shots.DrawGun(tip-direction*Vector3.forward*5,direction,Unit,bench.gun);
        shots.Render(Unit);
        shots.RenderEffects(null,Mathf.Max(0,bench.TimePassed-drawnTime),rangeKick:kick);
        drawnTime=bench.TimePassed;
        bench.particles.Render(Unit,game.pixelRenderer?.GpuDetails==true,camera);
        camera.Render();
        dirty=false;
        return view;
    }
}
