using UnityEngine;

internal enum DebrisKind { Pellet, Blast, Pierce, Collapse, Actor, Absorb, Compress }

internal struct DebrisTuning
{
    internal float impulse,drag,gravity,spin,bounce,friction;
    internal static DebrisTuning Default=>new(){impulse=1,drag=1,gravity=1,spin=1,bounce=1,friction=1};
}

public partial class FreeParticles
{
    internal DebrisTuning motion=DebrisTuning.Default;
    internal Vector3 DebrisPosition(int i)=>details[i].position;
    internal void ResetDebrisSeed()=>impactSeed=serial=0;

    // Одна траектория на выбитую клетку. Вещество хранится в основном пуле,
    // поворот и движение — в details. В обоих пулах удаление меняет индексы.
    void LinkDebris(int k)
    {
        visuals[k].detail=detailCount;
        ref var d=ref details[detailCount-1];
        d.particle=k+1;
        SyncDebris(k,d);
    }

    void SyncDebris(int k,in Detail d)
    {
        px[k]=d.position.x;py[k]=d.position.y;pz[k]=d.position.z;
        vx[k]=d.velocity.x;vy[k]=d.velocity.y;vz[k]=d.velocity.z;
        page[k]=d.age;
    }

    bool AdvanceDebris(int k)
    {
        ref var d=ref details[visuals[k].detail-1];
        SyncDebris(k,d);
        if(!d.landed)return false;
        LandCurrent(k);
        return true;
    }

    void RemoveDetail(int i)
    {
        int particle=details[i].particle;
        if(particle!=0)visuals[particle-1].detail=0;
        details[i]=details[--detailCount];
        if(details[i].particle!=0 && i<detailCount)visuals[details[i].particle-1].detail=i+1;
        details[detailCount]=default;
    }

    void TrimDetails()
    {
        int limit=animateFragments?Budget:0;
        while(detailCount>limit)RemoveDetail(detailCount-1);
    }

    static Vector3 Noise(ref uint seed)=>new(Sample(ref seed)*2-1,Sample(ref seed)*2-1,Sample(ref seed)*2-1);

    // Начальная поза совпадает с исходной клеткой. Отложенный старт сохраняет
    // силуэт края пробоины на несколько кадров. Случайные числа локальны для VFX.
    internal bool BreakVoxel(Vector3 pos,byte mat,DebrisKind kind,Vector3 offset,Vector3 shot,
        float power,float proximity,Vector3 inherited,Color32 light,Vector3Int pixelKey=default,
        Quaternion pixelBasis=default,float pixelStep=0,int finish=0)
    {
        if(!animateFragments || detailCount>=Budget || library==null || mat==0 || mat>=library.materials.Count)
            return false;
        uint seed=unchecked(++impactSeed*2654435761u);
        var def=library.materials[mat];
        Cube(pos,default,mat,def,light,waves?.Current,false,ref seed);
        ref var d=ref details[detailCount-1];
        var random=Noise(ref seed);
        Vector3 axis=shot.normalized;
        var radial=offset.sqrMagnitude>.001f?offset.normalized:random.normalized;
        float energy=(.34f+.66f*proximity)*(.69f+.74f*Sample(ref seed));
        float speed=Mathf.Clamp(14+power*.95f,17,68)*energy;
        Vector3 dir;
        switch(kind)
        {
            case DebrisKind.Pellet:
                dir=-axis*1.5f+Vector3.ProjectOnPlane(radial*.53f+random*.9f,axis)+Vector3.up*.27f;
                speed*=.87f;
                break;
            case DebrisKind.Pierce:
                float depth=Vector3.Dot(offset,axis);
                bool exit=depth>.5f || depth>=0 && Sample(ref seed)<.52f;
                dir=(exit?axis:-axis)*1.5f+random*.56f+Vector3.up*.18f;
                break;
            case DebrisKind.Collapse:
                dir=new Vector3(random.x*.85f,-.5f,random.z);
                speed=1.6f+Sample(ref seed)*2.5f;
                d.angular*=.34f;
                break;
            case DebrisKind.Actor:
                dir=axis*.94f+radial*.78f+random*.6f+Vector3.up*.35f;
                speed*=.7f;
                break;
            default:
                dir=radial*.83f+random*.96f-axis*(.91f+.91f*Sample(ref seed))+Vector3.up*.48f;
                break;
        }
        d.delay=(1-proximity)*.044f+Sample(ref seed)*.012f;
        d.velocity=Vector3.ClampMagnitude(inherited,36)+dir.normalized*(speed*motion.impulse*d.inverseMass);
        d.angular*=Mathf.Lerp(.48f,1.52f,energy);
        if(kind!=DebrisKind.Actor && pixelStep>=0)
        {
            int pieces=kind==DebrisKind.Blast && proximity>=.8f?64:proximity>=.35f?16:6;
            SplitPixels(ref d,def,shot.sqrMagnitude>.0001f?shot:-offset,pieces,pixelKey,pixelBasis,pixelStep,finish);
        }
        return true;
    }

    void Cube(Vector3 pos,Vector3 velocity,byte material,MatDef d,Color32 light,ImpactWaves.Group group,
        bool landed,ref uint seed)
    {
        var tint=d.color*(1+(Sample(ref seed)-.5f)*d.colorVariation);
        tint.a=d.glow;
        float inv=Mathf.Clamp(1/Mathf.Sqrt(Mathf.Clamp(d.density,.6f,4)),.73f,1.18f)*(.83f+.35f*Sample(ref seed));
        var spin=Noise(ref seed).normalized*(d.fragmentSpin*inv*(.65f+1.35f*Sample(ref seed)));
        details[detailCount++]=new Detail {position=pos,velocity=velocity,material=material,
            rotation=Quaternion.identity,angular=spin,inverseMass=inv,
            rebound=(d.customElasticity?d.Elasticity:.31f+.16f*Sample(ref seed))*inv,
            lifetime=.53f+.19f*Sample(ref seed),tint=tint,light=light,group=group,landed=landed};
    }

    static Quaternion Flat(Quaternion q)
    {
        // Ближайшая из шести граней. Поворот вокруг вертикали остаётся свободным.
        Vector3 up=Quaternion.Inverse(q)*Vector3.up;
        int axis=Mathf.Abs(up.x)>Mathf.Abs(up.y)?0:1;
        if(Mathf.Abs(up.z)>Mathf.Abs(up[axis]))axis=2;
        Vector3 face=default;
        face[axis]=Mathf.Sign(up[axis]);
        return Quaternion.FromToRotation(q*face,Vector3.up)*q;
    }

    bool Sweep(ref Detail d,int axis,float dt)
    {
        float speed=d.velocity[axis];
        if(Mathf.Abs(speed)<.0001f)return false;
        float sign=speed>0?1:-1;
        var next=d.position;
        next[axis]+=speed*dt;
        float probe=next[axis]+sign*.5f;
        int wall=Mathf.FloorToInt(probe);
        // При точном касании стартовая грань принадлежит своей клетке.
        // Сравнение целых плоскостей работает и на далёких координатах мира.
        int last=sign>0 ? Mathf.CeilToInt(d.position[axis]+.5f)-1 : Mathf.FloorToInt(d.position[axis]-.5f);
        if(wall==last)
        {
            d.position=next;
            return false;
        }
        var point=next;
        point[axis]=probe;
        if(!BlockedDetail(point) && (d.particle==0 || w.ContainsXZ(Mathf.FloorToInt(point.x),Mathf.FloorToInt(point.z))))
        {
            d.position=next;
            return false;
        }
        d.position[axis]=wall+.5f-sign;
        var normal=Vector3.zero;
        normal[axis]=-sign;
        float impact=Mathf.Abs(speed);
        if(d.particle!=0 && impact>13 && pbounce[d.particle-1]==0)
        {
            pbounce[d.particle-1]=1;
            w.sound?.Fragment(d.position*w.sound.Scale,d.material,impact*w.sound.Scale*.041f);
        }
        float bounce=impact>4.5f?Mathf.Min(.75f,d.rebound*motion.bounce):0;
        d.velocity[axis]=0;
        if(impact>1)
        {
            d.angular=d.angular*.59f+Vector3.Cross(normal,d.velocity)*18;
            d.velocity*=Mathf.Max(.26f,1-.21f*motion.friction);
        }
        d.velocity[axis]=-speed*bounce;
        return axis==1 && speed<0 && bounce==0;
    }

    void MoveDetail(ref Detail d,float h)
    {
        if(w.current.Settings.enabled && w.current.Settings.particles)
            d.velocity=Drift(d.position,d.velocity,d.material,h);
        float flight=d.age-d.delay;
        // Короткое торможение сразу после выброса, дальше обычная баллистика.
        float drag=.28f+8.8f*Mathf.Clamp01(1-flight/.155f)*d.inverseMass;
        d.velocity*=Mathf.Exp(-drag*motion.drag*h);
        d.velocity.y-=h*49*motion.gravity;
        int steps=Mathf.Clamp(Mathf.CeilToInt(d.velocity.magnitude*h*1.9f),1,12);
        float dt=h/steps;
        bool ground=false;
        for(int j=0;j<steps;j++)
        {
            Sweep(ref d,0,dt);
            Sweep(ref d,2,dt);
            ground=Sweep(ref d,1,dt);
            int k=d.particle-1;
            if(k>=0 && combat!=null && !visuals[k].touchedActor)
                visuals[k].touchedActor=combat.Fragment(d.position,d.velocity,d.material,null,false,pm[k],visuals[k].coating,fragmentTargets);
        }
        if(ground)
        {
            d.velocity=Vector3.MoveTowards(d.velocity,Vector3.zero,32*motion.friction*h);
            d.angular=Vector3.Lerp(d.angular,Vector3.Cross(Vector3.up,d.velocity)*65,14*h);
            if(d.velocity.sqrMagnitude<.36f)
            {
                d.velocity=default;
                d.angular=default;
                var flat=Flat(d.rotation);
                d.rotation=Quaternion.RotateTowards(d.rotation,flat,560*h);
                if(Quaternion.Dot(d.rotation,flat)>.99999f){d.rotation=flat;d.landed=true;}
                return;
            }
        }
        if(d.angular.sqrMagnitude>.01f)
            d.rotation=Quaternion.AngleAxis(d.angular.magnitude*h*motion.spin,d.angular)*d.rotation;
    }

    // Ячейка шириной два вокселя. Для пары с расстоянием до одного вокселя
    // достаточно проверить восемь ячеек у ближайшего угла. Индексы храним +1.
    readonly int[] heads=new int[8192],links=new int[4096];
    static int Bucket(int x,int y,int z)=>unchecked((x*73856093 ^ y*19349663 ^ z*83492791)&8191);

    void Separate(ref Detail d,Vector3 push)
    {
        if(d.landed)return;
        // Запрещаем поправке проталкивать обломок в опору или за стену.
        for(int axis=0;axis<3;axis++)
        {
            if(Mathf.Abs(push[axis])<.001f)continue;
            Vector3 p=d.position;
            p[axis]+=push[axis]+Mathf.Sign(push[axis])*.5f;
            if(!BlockedDetail(p) && (d.particle==0 || w.ContainsXZ(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.z))))
                d.position[axis]+=push[axis];
        }
    }

    void Neighbours(int i)
    {
        ref var a=ref details[i];
        var p=Vector3Int.FloorToInt(a.position-Vector3.one);
        int x=p.x>>1,y=p.y>>1,z=p.z>>1;
        int budget=24;
        for(int k=0;k<8 && budget>0;k++)
        {
            int b=Bucket(x+(k&1),y+((k>>1)&1),z+(k>>2));
            for(int j=heads[b]-1;j>=0 && budget-->0;j=links[j]-1)
            {
                ref var other=ref details[j];
                if(a.landed && other.landed)continue;
                var delta=a.position-other.position;
                float r2=delta.sqrMagnitude;
                if(r2>=1 || r2<.000001f)continue;
                float distance=Mathf.Sqrt(r2);
                var n=delta/distance;
                float approaching=Vector3.Dot(other.velocity-a.velocity,n);
                if(distance<.97f)
                {
                    Vector3 correction=n*Mathf.Min(.13f,(.97f-distance)*.38f);
                    Separate(ref a,correction);
                    Separate(ref other,-correction);
                }
                if(approaching<=0 || approaching<=2 && (a.landed || other.landed))continue;
                float push=(1+Mathf.Min(.55f,.29f*motion.bounce))*approaching/(a.inverseMass+other.inverseMass);
                var twist=Vector3.Cross(n,a.velocity-other.velocity)*7;
                a.velocity+=n*(push*a.inverseMass);
                other.velocity-=n*(push*other.inverseMass);
                a.angular+=twist*a.inverseMass;
                other.angular+=twist*other.inverseMass;
                if(approaching>2)
                {
                    if(a.landed){a.landed=false;a.rest=0;}
                    if(other.landed){other.landed=false;other.rest=0;}
                }
            }
        }
        var c=Vector3Int.FloorToInt(a.position*.5f);
        int bin=Bucket(c.x,c.y,c.z);
        links[i]=heads[bin];
        heads[bin]=i+1;
    }

    const float DebrisStep=1f/120;
    float debrisClock;
    void StepDetails(float dt)
    {
        TrimDetails();
        if(dt<=0 || detailCount==0)return;
        debrisClock+=dt;
        while(debrisClock>=DebrisStep)
        {
            debrisClock-=DebrisStep;
            bool moving=false;
            for(int i=detailCount-1;i>=0;i--)
            {
                ref var d=ref details[i];
                if(d.particle!=0 && w.Windowed && !w.ContainsXZ((int)d.position.x,(int)d.position.z))continue;
                d.age+=DebrisStep;
                if(d.material==0)
                {
                    if(d.age<d.lifetime)continue;
                }
                else
                {
                    if(d.age<d.delay)continue;
                    if(d.landed && !BlockedDetail(d.position-Vector3.up*.51f))
                    {d.landed=false;d.rest=0;}
                    if(!d.landed)
                    {
                        MoveDetail(ref d,DebrisStep);
                        moving=true;
                        if(d.particle!=0 || w.ContainsXZ(Mathf.FloorToInt(d.position.x),Mathf.FloorToInt(d.position.z)))continue;
                    }
                    else
                    {
                        if(d.particle!=0 || d.group!=null && waves!=null && waves.Now<d.group.until)continue;
                        d.rest+=DebrisStep;
                        if(d.rest<d.lifetime)continue;
                    }
                }
                RemoveDetail(i);
            }
            if(!moving || detailCount<2)continue;
            System.Array.Clear(heads,0,heads.Length);
            for(int i=0;i<detailCount;i++)
                if(details[i].material!=0 && details[i].age>=details[i].delay)Neighbours(i);
        }
    }
}
