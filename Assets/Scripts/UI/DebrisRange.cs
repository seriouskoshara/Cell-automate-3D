using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static GunPaint;

// Полигон повторяет одно и то же разрушение по тикам. Форма пробоины фиксирована,
// чтобы при сравнении двух настроек менялись только траектории.
internal sealed partial class DebrisRange : System.IDisposable
{
    const float Step=1f/120;
    const int HitFrame=24;
    static readonly Vector3Int Hit=new(24,9,26);
    static readonly Vector3 Center=(Vector3)Hit+Vector3.one*.5f;
    static readonly string[] Names={"Дробь","Взрыв","Пробитие","Обвал","Противник","Поглощение","Сжатие"};
    static readonly float[] Speeds={1,.5f,.25f,.1f};
    readonly VoxelWorld world=new(48,32,48);
    readonly CellOperations ops;
    readonly FreeParticles game;
    readonly int waveStrength;
    internal readonly FreeParticles particles;
    readonly ShotEffects fx=new();
    readonly List<Vector3Int> target=new();
    readonly byte stone,wood;
    internal DebrisKind mode {get;private set;}
    int frame,speed;
    float accumulator;
    bool paused,dirty=true;
    float yaw=34,pitch=23,zoom=1;
    Color Light=>mode switch {
        DebrisKind.Collapse=>Color.clear,DebrisKind.Absorb=>new Color(.73f,.4f,1),
        DebrisKind.Compress=>new Color(.41f,1,.56f),DebrisKind.Blast=>new Color(1,.48f,.15f),
        _=>new Color(.18f,.84f,1)
    };

    internal DebrisRange(MaterialLibrary lib,MaterialRegistry reg,FreeParticles game,int waveStrength=100)
    {
        this.game=game;
        this.waveStrength=waveStrength;
        library=lib;
        registry=reg;
        stone=GunMaterial.Resolve(GunCard.Stone,lib,reg);
        if(stone==0)stone=(byte)Mathf.Max(1,lib.materials.FindIndex(m=>m.kind==MatKind.Solid));
        int index=lib.materials.FindIndex(m=>m.name=="Wood");
        wood=index>0 && index<reg.n ? (byte)index : stone;
        ops=new CellOperations(world){previewOnly=true};
        ops.SetKinds(reg.kind);
        fx.waves=new ImpactWaves(world,reg);
        particles=new FreeParticles(world,ops,reg,512){waves=fx.waves,motion=game.motion,
            returnDebrisToWorld=false,pixelVoxels=game.pixelVoxels};
        particles.SetLibrary(lib);
        for(int z=0;z<48;z++)for(int x=0;x<48;x++)ops.Create(world.Idx(x,0,z),stone);
        Replay(DebrisKind.Blast);
    }

    int Index(Vector3Int p)=>world.Idx(p.x,p.y,p.z);
    internal void Replay(DebrisKind kind)
    {
        frame=0;
        accumulator=0;
        mode=kind;
        dirty=true;
        particles.Clear();
        particles.ResetDebrisSeed();
        fx.Clear();
        fx.waves.ResetReplay();
        foreach(var p in target)if(world.g[Index(p)]!=0)ops.Clear(Index(p));
        target.Clear();
        for(int x=-10;x<=10;x++)for(int y=-8;y<=6;y++)for(int z=-5;z<=2;z++)
        {
            bool add=mode switch {
                DebrisKind.Actor=>z==0 && (y>=-4 && y<=0 && Mathf.Abs(x)<=2 ||
                    y>=1 && y<=3 && Mathf.Abs(x)<=1 || y< -4 && Mathf.Abs(x)==1),
                DebrisKind.Collapse=>Mathf.Abs(x)<=5 && (z>=-2 && z<=0 && y>=-1 && y<=0 ||
                    z<=2 && y<=-5 && y<=z-3),
                DebrisKind.Pierce=>z>=0,
                _=>z==0
            };
            if(!add)continue;
            var p=Hit+new Vector3Int(x,y,z);
            target.Add(p);
            ops.Create(Index(p),mode==DebrisKind.Collapse && y< -1?stone:wood);
        }
    }

    void Fire()
    {
        bool pull=mode is DebrisKind.Absorb or DebrisKind.Compress;
        using var strike=Light.a>0 && mode!=DebrisKind.Actor?fx.waves.Begin(Hit,Vector3Int.back,
            pellet:mode==DebrisKind.Pellet,area:mode==DebrisKind.Blast):default;
        foreach(var cell in target)
        {
            var d=cell-Hit;
            float radius=mode switch {
                DebrisKind.Pellet=>1.83f,DebrisKind.Pierce=>2.85f,DebrisKind.Blast=>4.35f,_=>5.3f
            };
            if(mode==DebrisKind.Collapse ? d.y< -1 : mode!=DebrisKind.Actor && d.magnitude>radius)continue;
            int i=Index(cell);
            byte mat=world.g[i];
            ops.Clear(i);
            Vector3 from=Center+(Vector3)d;
            if(pull)fx.Pull(from,Center,Light,mode==DebrisKind.Compress);
            else if(particles.BreakVoxel(from,mat,mode,d,Vector3.forward,32,
                Mathf.Clamp01(1-d.magnitude/radius),mode==DebrisKind.Actor?Vector3.right*8:mode==DebrisKind.Collapse?Vector3.back*2.7f:default,default)
                && particles.pixelVoxels && mode!=DebrisKind.Actor)
                particles.ActorChip(TargetPaint(cell,mat),null);
        }
    }

    internal void Advance()
    {
        dirty=true;
        if(++frame==HitFrame)Fire();
        fx.Step(Step);
        particles.Step(Step);
    }

    internal void Tick(float dt)
    {
        if(tab!=Tab.Debris){TickWeapon(dt);return;}
        if(!paused)
        {
            accumulator+=Mathf.Min(.1f,dt)*Speeds[speed];
            while(accumulator>=Step)
            {
                accumulator-=Step;
                Advance();
                if(frame>=420 && particles.DetailCount==0)Replay(mode);
            }
        }
        if(dirty || !view || !view.IsCreated())Render();
    }

    Camera camera;
    RenderTexture view;
    Material surface;
    Mesh cube;
    MaterialPropertyBlock props;
    readonly Matrix4x4[] matrices=new Matrix4x4[1023];
    readonly Vector4[] ink=new Vector4[1023];
    readonly Vector4[] pixels=new Vector4[1023];
    int written;

    void Batch()
    {
        if(written==0)return;
        props.SetFloat("_Weapon",tab==Tab.Debris?0:1);
        props.SetVectorArray("_Paint",ink);
        props.SetVectorArray("_Pixels",pixels);
        Graphics.DrawMeshInstanced(cube,0,surface,matrices,written,props,ShadowCastingMode.Off,false,31,camera);
        written=0;
    }
    Color TargetPaint(Vector3Int p,byte mat)
    {
        Color paint=mat==stone?new Color(.33f,.43f,.48f):new Color(.58f,.39f,.27f);
        if(mode==DebrisKind.Actor)paint=new Color(.67f,.33f,.23f);
        if(!game.pixelVoxels || mode==DebrisKind.Actor)
            paint*=.94f+((p.x*13+p.y*7+p.z)%7)*.016f;
        paint.a=0;
        return paint;
    }

    Vector4 PixelPaint(Vector3Int cell,byte id)=>game.pixelVoxels
        ?new Vector4(VoxelRenderer.PixelSeed(cell),VoxelRenderer.PixelStrength(library.materials[id]),0,0):default;

    void Box3(Vector3 p,Quaternion q,Vector3 scale,Color color,Vector4 grain=default)
    {
        pixels[written]=grain;
        ink[written]=color;
        matrices[written++]=Matrix4x4.TRS(p,q,scale);
        if(written==matrices.Length)Batch();
    }

    void PrepareView()
    {
        if(!camera)
        {
            camera=new GameObject("Испытательный полигон"){hideFlags=HideFlags.HideAndDontSave}.AddComponent<Camera>();
            camera.enabled=false;
            camera.cullingMask=1<<31;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.033f,.066f,.094f);
            camera.fieldOfView=36;
            camera.nearClipPlane=.1f;
            camera.farClipPlane=125;
            camera.allowHDR=false;
            view=new RenderTexture(1000,625,24);
            camera.targetTexture=view;
            cube=Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            surface=new Material(Shader.Find("Hidden/DebrisRange")){enableInstancing=true};
            props=new MaterialPropertyBlock();
        }
    }

    internal RenderTexture Render()
    {
        PrepareView();
        var focus=Center-new Vector3(0,3.3f,3.8f);
        var orientation=Quaternion.Euler(pitch,yaw,0);
        camera.transform.SetPositionAndRotation(focus-orientation*Vector3.forward*(39/zoom),orientation);
        Box3(new Vector3(24,.5f,24),Quaternion.identity,new Vector3(48,1,48),new Color(.14f,.22f,.28f,-1));
        fx.waves.Evaluate(Shrink,waveStrength);
        foreach(var p in target)
        {
            byte m=world.g[Index(p)];
            if(m==0)continue;
            Color paint=TargetPaint(p,m);
            var grain=mode==DebrisKind.Actor?default:PixelPaint(p,m);
            var pos=(Vector3)p+Vector3.one*.5f;
            if(fx.waves.TryCell(p,out var pose))Box3(pos+pose.offset,Quaternion.identity,pose.scale,paint,grain);
            else Box3(pos,Quaternion.identity,Vector3.one,paint,grain);
        }
        for(int i=0;i<particles.DetailCount;i++)
        {
            Vector3 p=particles.DebrisPosition(i);
            float strength=1/(1+Mathf.Max(0,p.y-1.5f)*.38f);
            Box3(new Vector3(p.x,1.005f,p.z),Quaternion.identity,new Vector3(1.42f,.005f,1.42f),
                new Color(.07f,.11f,.15f,-2-strength));
        }
        if(frame<HitFrame && mode!=DebrisKind.Collapse)
            Box3(Center-Vector3.forward*((HitFrame-frame)*.64f),Quaternion.identity,Vector3.one,Light);
        for(int i=0;i<fx.cellCount;i++)
        {
            ref var m=ref fx.cells[i];
            Vector3 p=ShotEffects.PullPose(m,m.target,out var rotation);
            Box3(p,rotation,Vector3.one,m.color);
        }
        if(mode==DebrisKind.Compress && frame>=HitFrame+36)
            for(int x=-2;x<=2;x++)for(int y=-2;y<=2;y++)for(int z=-2;z<=2;z++)
                if(x*x+y*y+z*z<=6)Box3(Center+new Vector3(x,y,z),Quaternion.identity,Vector3.one,new Color(.28f,.62f,.46f,0));
        Batch();
        particles.Render(1,game.pixelRenderer?.GpuDetails==true,camera);
        camera.Render();
        dirty=false;
        return view;
    }

    public void Dispose()
    {
        weaponModel?.Dispose();
        if(modelSurface)Object.Destroy(modelSurface);
        bench?.Dispose();
        fx.waves.Clear();
        particles.Dispose();
        if(camera)
        {
            camera.targetTexture=null;
            Object.Destroy(camera.gameObject);
            view.Release();
            Object.Destroy(view);
            Object.Destroy(surface);
        }
    }

    static float Adjust(int row,string title,float value,float min,float max)
    {
        float y=111+row*71;
        Label(854,y,206,25,title,Text,16);
        Label(1057,y,71,25,value.ToString("0.00")+"×",Ice,15,true,TextAnchor.MiddleRight);
        return Mathf.Round(MenuControls.Slider(new Rect(854,y+27,274,28),value,min,max)*100)*.01f;
    }

    void DrawDebris()
    {
        XenoMenu.Frame(new Rect(6,7,1148,686),Ice,71);
        for(int i=0;i<Names.Length;i++)
            if(MenuControls.Key(new Rect(25+i*159,23,152,40),Names[i],(int)mode==i,16))
            {
                paused=false;
                Replay((DebrisKind)i);
            }
        var viewport=new Rect(26,97,800,500);
        if(view)GUI.DrawTexture(viewport,view);
        var ev=Event.current;
        if(viewport.Contains(ev.mousePosition))
        {
            if(ev.type==EventType.ScrollWheel){dirty=true;zoom=Mathf.Clamp(zoom-ev.delta.y*.055f,.65f,2.4f);ev.Use();}
            if(ev.type==EventType.MouseDrag && GUIUtility.hotControl==0)
            {
                dirty=true;
                yaw+=ev.delta.x*.55f;
                pitch=Mathf.Clamp(pitch+ev.delta.y*.38f,3,80);
                ev.Use();
            }
        }
        Box(37,108,217,31,Ink);
        Label(48,108,200,31,$"{frame*Step:0.000} с    /    {particles.DetailCount+fx.cellCount} куб.",Ice,15,true);
        if(MenuControls.Key(new Rect(710,108,105,31),"Сброс вида"))
        {yaw=34;pitch=23;zoom=1;dirty=true;}
        Label(31,596,795,33,"Тяните мышью для поворота камеры    ·    Колесо меняет масштаб    ·    Шаг продвигает время на один тик",Soft,14);
        if(MenuControls.Key(new Rect(26,632,153,41),"Повторить",false,16,true,true))
        {paused=false;Replay(mode);}
        if(MenuControls.Key(new Rect(187,632,150,41),paused?"Продолжить":"Пауза",paused,16))paused=!paused;
        if(MenuControls.Key(new Rect(345,632,141,41),"Шаг  1/120 с",false,15)){paused=true;Advance();}
        for(int i=0;i<Speeds.Length;i++)
            if(MenuControls.Key(new Rect(504+82*i,632,76,41),Speeds[i]+"×",speed==i,15))speed=i;

        bool guided=mode is DebrisKind.Absorb or DebrisKind.Compress;
        if(guided)Label(854,82,278,25,"Притяжение по заданной траектории",Gold,14);
        bool enabled=GUI.enabled;
        GUI.enabled=enabled && !guided;
        ref var t=ref particles.motion;
        t.impulse=Adjust(0,"Импульс",t.impulse,.1f,2.5f);
        t.drag=Adjust(1,"Сопротивление воздуха",t.drag,0,3);
        t.gravity=Adjust(2,"Гравитация",t.gravity,.25f,2.5f);
        t.spin=Adjust(3,"Вращение",t.spin,0,3);
        t.bounce=Adjust(4,"Отскок",t.bounce,0,2);
        t.friction=Adjust(5,"Трение",t.friction,.1f,3);
        GUI.enabled=enabled;
        if(MenuControls.Key(new Rect(854,544,133,40),"По умолчанию")){t=DebrisTuning.Default;Replay(mode);}
        if(MenuControls.Key(new Rect(995,544,133,40),"Из игры")){t=game.motion;Replay(mode);}
        bool same=t.Equals(game.motion);
        Label(854,592,278,35,same?"В игре те же настройки":"Изменения только на полигоне",same?Mint:Gold,15);
        if(MenuControls.Key(new Rect(854,632,274,41),"Применить в этой сессии",false,16,!same,true))
            game.motion=t;
    }
}
