using UnityEngine;

// Снимок после движения и наведения, общий для света и видимости в этом кадре.
internal readonly struct PlayerSight
{
    internal readonly Vector3 origin,axis;
    internal readonly float range,beamX,beamY;
    readonly Vector3 right,up,center;
    internal readonly float radius;
    readonly float width,height;
    readonly bool lampOn;
    // В первом лице дальность тела ограничена кадром с настоящими
    // вокселями. Геометрия линзы остаётся общей для света и реакции ИИ.
    readonly Vector3 eye,front,across,eyeUp;
    readonly float far,tanX,tanY;
    internal bool FromEyes => far>0;

    internal PlayerSight(PlayerController player,RenderOptions options,Camera camera=null)
    {
        this=default;
        if(camera)
        {
            var pose=camera.transform;
            eye=pose.position;
            front=pose.forward;
            across=pose.right;
            eyeUp=pose.up;
            far=camera.farClipPlane;
            tanY=Mathf.Tan(camera.fieldOfView*.5f*Mathf.Deg2Rad);
            tanX=tanY*camera.aspect;
        }
        var forward=Vector3.ProjectOnPlane(player.Visual.forward,Vector3.up).normalized;
        if(forward.sqrMagnitude<.01f) forward=Vector3.forward;
        origin=ChestLight.Position(player,forward);
        center=player.pos;
        radius=Mathf.Clamp(options.sightRadius,0,RenderOptions.MaxSightRadius);
        axis=ChestLight.Direction(origin,forward,player.LightTarget,options.beamTilt);
        lampOn=options.chestLight && options.beamBrightness>0;
        range=Mathf.Clamp(options.beamRange,2,30);
        right=Vector3.Cross(Vector3.up,axis).normalized;
        up=Vector3.Cross(axis,right);
        float horizontal=Mathf.Clamp(options.beamAngle,20,140)*.5f;
        const float vertical=23;
        int margin=Mathf.Clamp(options.sightMargin,0,15);
        beamX=Mathf.Tan(horizontal*Mathf.Deg2Rad);
        beamY=Mathf.Tan(vertical*Mathf.Deg2Rad);
        width=Mathf.Tan((horizontal+margin)*Mathf.Deg2Rad);
        height=Mathf.Tan((vertical+margin)*Mathf.Deg2Rad);
    }

    internal float Lateral(Vector3 point) => Vector3.Dot(point-origin,right);
    internal bool Contains(Vector3 point)
    {
        // Расстояние на земле от игрока, независимо от смещения и наклона линзы.
        float x=point.x-center.x,z=point.z-center.z;
        return radius>0 && x*x+z*z<=radius*radius || Inside(point,width,height);
    }
    // Проекция габаритов на оси луча. Оставляем запас на границе:
    // длинную штору и тень чанка нельзя отсекать по одному лишь центру.
    internal bool Overlaps(Bounds box, float margin, bool beamOnly=false)
    {
        if (range<=0) return false;
        Vector3 e=box.extents, c=box.center;
        if(!beamOnly && radius>0)
        {
            float x=Mathf.Max(0,Mathf.Abs(c.x-center.x)-e.x);
            float z=Mathf.Max(0,Mathf.Abs(c.z-center.z)-e.z);
            if(x*x+z*z<=(radius+margin)*(radius+margin))return true;
        }
        Vector3 d=c-origin;
        float reach=Vector3.Dot(d,axis), span=Extent(axis,e)+margin;
        if(reach+span<0 || reach-span>range)return false;
        float far=Mathf.Min(range,reach+span);
        return Mathf.Abs(Vector3.Dot(d,right))<=far*(beamOnly?beamX:width)+Extent(right,e)+margin &&
               Mathf.Abs(Vector3.Dot(d,up))<=far*(beamOnly?beamY:height)+Extent(up,e)+margin;

        static float Extent(Vector3 n,Vector3 v)=>Mathf.Abs(n.x)*v.x+Mathf.Abs(n.y)*v.y+Mathf.Abs(n.z)*v.z;
    }

    internal bool Illuminates(Vector3 point) => Inside(point,beamX,beamY);

    // Восьмигранное сечение и дальность вдоль оси, как в WorldIrradiance.ChestBeam.
    bool Inside(Vector3 point,float slopeX,float slopeY)
    {
        var d=point-origin;
        float z=Vector3.Dot(d,axis);
        if(z<.045f || z>=range) return false;
        float x=Mathf.Abs(Vector3.Dot(d,right))/slopeX;
        float y=Mathf.Abs(Vector3.Dot(d,up))/slopeY;
        return x<=z && y<=z && (x+y)*.685f<=z;
    }

    // Для ИИ достаточно первого освещённого места на оси луча. Точку берём
    // перед гранью, иначе луч от наблюдателя попадёт в саму преграду.
    internal bool TryLightSpot(VoxelWorld world,MaterialRegistry registry,float vs,out Vector3 spot)
    {
        spot=default;
        if(SightLine.Light(world,registry,vs,origin,origin+axis*range,out int cell) ||
            cell<0) return false;
        world.Coords(cell,out int x,out int y,out int z);
        var voxel=new Bounds(new Vector3(x+.5f,y+.5f,z+.5f)*vs,Vector3.one*vs);
        if(!voxel.IntersectRay(new Ray(origin,axis),out float distance) || distance<vs*.25f) return false;
        spot=origin+axis*(distance-vs*.2f);
        return true;
    }

    bool ClearTo(Vector3 point,VoxelWorld world,MaterialRegistry registry,float vs,bool eyes)
    {
        if(eyes)
        {
            var d=point-eye;
            float z=Vector3.Dot(front,d);
            if(z<=0 || z>far || Mathf.Abs(Vector3.Dot(d,across))>tanX*z ||
                Mathf.Abs(Vector3.Dot(d,eyeUp))>tanY*z)return false;
            if(SightLine.Clear(world,registry,vs,eye,point,out _))return true;
            // За стеклом нужны обе линии — от глаз и от включённой линзы.
            return lampOn && Illuminates(point) && SightLine.Light(world,registry,vs,origin,point,out _) &&
                SightLine.Light(world,registry,vs,eye,point,out _);
        }
        if(!Contains(point)) return false;
        // За стеклом видна только точка, на которую попал сам луч, без запаса обзора.
        return lampOn && Illuminates(point)
            ? SightLine.Light(world,registry,vs,origin,point,out _)
            : SightLine.Clear(world,registry,vs,origin,point,out _);
    }

    internal bool Sees(PlayerController target,VoxelWorld world,MaterialRegistry registry,float vs,bool sectorOnly=false)
    {
        // Проверяем одну и ту же точку и на попадание в область обзора, и на преграды.
        var center=target.Bounds.center;
        if(target.life.conceal>0 && !Illuminates(center) &&
            (center-origin).sqrMagnitude>radius*radius*Mathf.Pow(1-Mathf.Min(.75f,target.life.conceal),2))return false;
        var offset=Vector3.up*target.height;
        bool eyes=FromEyes && !sectorOnly;
        if(ClearTo(center,world,registry,vs,eyes) ||
           ClearTo(center+offset*.32f,world,registry,vs,eyes) ||
           ClearTo(center-offset*.3f,world,registry,vs,eyes)) return true;
        var shoulder=center+offset*.15f;
        var side=(eyes?across:right)*(target.radius*.65f);
        return ClearTo(shoulder+side,world,registry,vs,eyes) || ClearTo(shoulder-side,world,registry,vs,eyes);
    }
}

internal static class SightLine
{
    // Свет проходит через лист окна и через Glass в сетке или теле.
    // Обычный обзор, выстрел и проекция по-прежнему упираются в стекло.
    internal static bool Light(VoxelWorld world,MaterialRegistry registry,float vs,
        Vector3 a,Vector3 b,out int obstacle) =>
        Clear(world,registry,vs,a,b,out obstacle,includeBodies:true,transparentGlass:registry.transparentGlass);

    // DDA в координатах клеток. На границе окна нельзя видеть неизвестную колонку.
    internal static bool Clear(VoxelWorld world,MaterialRegistry registry,float vs,
        Vector3 a,Vector3 b,out int obstacle,bool bullet=false,bool includeBodies=false,byte transparentGlass=0)
    {
        return Trace(world,registry,vs,a,b,BodyManager.InWorld(world),out obstacle,bullet,includeBodies,transparentGlass);
    }

    // The manager is resolved on the main thread. Occupies reads its frozen cell map only.
    internal static bool Trace(VoxelWorld world,MaterialRegistry registry,float vs,
        Vector3 a,Vector3 b,BodyManager bodies,out int obstacle,bool bullet=false,bool includeBodies=false,byte transparentGlass=0)
    {
        obstacle=-1;
        Vector3 p=a/vs,q=b/vs,d=q-p;
        Vector3Int cell=Vector3Int.FloorToInt(p),end=Vector3Int.FloorToInt(q);
        int sx=d.x>0?1:-1,sy=d.y>0?1:-1,sz=d.z>0?1:-1;
        float Step(float v) => v==0 ? float.PositiveInfinity : 1/Mathf.Abs(v);
        float First(float x,int i,float v) => v==0 ? float.PositiveInfinity : (i+(v>0?1:0)-x)/v;
        float dx=Step(d.x),dy=Step(d.y),dz=Step(d.z);
        float tx=First(p.x,cell.x,d.x),ty=First(p.y,cell.y,d.y),tz=First(p.z,cell.z,d.z);
        // The ray advances monotonically. If both endpoints are inside the
        // window, only a chunk crossing can change the slot or load state.
        if(!world.In(cell.x,cell.y,cell.z))return false;
        int index=world.Idx(cell.x,cell.y,cell.z);
        if(!world.chunkLoaded[world.ChunkOf(index)])return false;
        bool inside=world.In(end.x,end.y,end.z);
        const int mask=VoxelWorld.ChunkMask, row=VoxelWorld.ChunkSize;
        int edgeX=sx>0?0:mask,edgeY=sy>0?0:mask,edgeZ=sz>0?0:mask;
        while(true)
        {
            byte id=world.g[index];
            if((transparentGlass==0 && world.PaneAt(index)) ||
                bodies?.Occupies(index,transparentGlass)==true)
            {
                if(includeBodies) obstacle=index;
                return false;
            }
            if(bullet ? !Projectiles.Passable(registry,id,0) : id!=transparentGlass && registry.Walkable(id))
            {
                obstacle=index;
                return false;
            }
            if(cell==end) return true;
            if(cell.x==end.x) tx=float.PositiveInfinity;
            if(cell.y==end.y) ty=float.PositiveInfinity;
            if(cell.z==end.z) tz=float.PositiveInfinity;
            if(tx<=ty && tx<=tz)
            {
                cell.x+=sx;tx+=dx;
                if(inside && (cell.x&mask)!=edgeX){index+=sx;continue;}
            }
            else if(ty<=tz)
            {
                cell.y+=sy;ty+=dy;
                if(inside && (cell.y&mask)!=edgeY){index+=sy*row*row;continue;}
            }
            else
            {
                cell.z+=sz;tz+=dz;
                if(inside && (cell.z&mask)!=edgeZ){index+=sz*row;continue;}
            }
            if(!inside && !world.In(cell.x,cell.y,cell.z))return false;
            index=world.Idx(cell.x,cell.y,cell.z);
            if(!world.chunkLoaded[world.ChunkOf(index)])return false;
        }
    }
}
