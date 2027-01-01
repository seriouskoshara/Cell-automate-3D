using UnityEngine;

// В координатах мира. Для картинки не создаются ни клетки, ни физические частицы.
internal sealed class ShotEffects
{
    internal ImpactWaves waves;

    internal struct Mark
    {
        internal Vector3 position, target;
        internal Color color;
        internal float age, lifetime, size, light;
        internal bool wire, pull, surface, compress;
        internal Transform attached, destination;
        internal ImpactWaves.Group group;
    }

    internal struct Pulse
    {
        internal Vector3 position, axis;
        internal Color color;
        internal GunCard shell;
        internal float age, lifetime, radius, phase;
    }

    internal readonly Pulse[] pulses=new Pulse[32];
    internal int pulseCount;
    internal void Burst(Vector3 at,Vector3 direction,Color color,GunCard shell,float radius,float phase)
    {
        // Совпавшие ветви делят один фронт волны. Не объединяем две разные краски.
        for(int i=pulseCount-1;i>=0;i--)
        {
            ref var prev=ref pulses[i];
            if(prev.shell!=shell || prev.age>.04f || prev.color!=color ||
                (prev.position-at).sqrMagnitude>(shell==GunCard.Contact?4:1))continue;
            prev.radius=Mathf.Max(prev.radius,radius);
            return;
        }
        if(pulseCount==pulses.Length)return;
        float life=shell switch
        {
            GunCard.Contact=>.095f,
            GunCard.Absorber or GunCard.Compressor=>.32f,
            GunCard.Blast=>.39f,
            GunCard.Buckshot or GunCard.Generator or GunCard.Replicator=>.165f,
            _=>.235f
        };
        pulses[pulseCount++]=new Pulse {position=at,axis=direction.sqrMagnitude>.0001f ? direction.normalized : Vector3.forward,
            color=color,shell=shell,radius=radius,phase=phase,lifetime=life};
    }

    // У вспышек отдельный резерв, чтобы первый большой взрыв не скрыл весь залп.
    internal readonly Mark[] flashes=new Mark[64], trails=new Mark[512], cells=new Mark[768];
    internal int flashCount,trailCount,cellCount;
    int replace;
    internal void Clear()
    {
        waves?.Clear();
        System.Array.Clear(cells,0,cellCount);
        flashCount=trailCount=cellCount=pulseCount=replace=0;
    }
    internal void Step(float dt)
    {
        if(dt<=0) return;
        waves?.Step(dt);
        Advance(flashes,ref flashCount,dt);
        Advance(trails,ref trailCount,dt);
        Advance(cells,ref cellCount,dt);
        for(int i=pulseCount-1;i>=0;i--)
        {
            pulses[i].age+=dt;
            if(pulses[i].age>=pulses[i].lifetime)pulses[i]=pulses[--pulseCount];
        }
    }
    void Advance(Mark[] marks,ref int count,float dt)
    {
        for(int i=count-1;i>=0;i--)
        {
            if(marks[i].group!=null)
                marks[i].age=(float)(waves.Now-marks[i].group.until);
            else marks[i].age+=dt;
            if(marks[i].age>=marks[i].lifetime)
            {
                marks[i]=marks[--count];
                marks[count]=default;
            }
        }
    }

    internal void Trail(Vector3 pos,Color color,float size,Vector3 segment,bool pellet)
    {
        int i=trailCount<trails.Length ? trailCount++ : replace++%trails.Length;
        trails[i]=new Mark {position=pos,target=segment,color=color,
            size=pellet?.15f:Mathf.Clamp(size,.29f,.54f),lifetime=pellet?.117f:.158f};
    }
    internal void Flash(Vector3 pos,Color color,float size=1,float light=6)
    {
        if(flashCount==flashes.Length)return;
        flashes[flashCount++]=new Mark {position=pos,color=color,size=size,light=light,surface=waves?.Started==true,lifetime=light>=5?.21f:.15f};
    }
    internal void Cell(Vector3 pos,Color color,float duration=.14f,float size=1.018f,float delay=0)
    {
        bool surface=waves?.Current!=null;
        if(surface)waves.Changed(Vector3Int.FloorToInt(pos));
        if(cellCount==cells.Length)return;
        cells[cellCount++]=new Mark {position=pos,color=color,size=size,wire=true,surface=surface,age=-delay,lifetime=duration};
    }
    internal void Pull(Vector3 pos,Vector3 to,Color color,bool compress=false,Transform destination=null)
    {
        if(cellCount==cells.Length)return;
        cells[cellCount++]=new Mark {position=pos,target=to,color=color,size=1,pull=true,compress=compress,destination=destination,
            lifetime=(compress?.33f:.24f)+Mathf.Min(.115f,(pos-to).magnitude*.013f)};
    }

    internal static Vector3 PullPose(in Mark mark,Vector3 target,out Quaternion rotation)
    {
        float t=Mathf.Clamp01(mark.age/mark.lifetime);
        Vector3 r=mark.position-target;
        float phase=mark.compress?Mathf.SmoothStep(0,1,t):t*t*t;
        float angle=mark.compress?32*t*(1-t):68*t*t;
        var axis=Vector3.Cross(r,Vector3.up)+Vector3.up;
        rotation=Quaternion.AngleAxis(angle,axis);
        // При сжатии собираем плотное ядро, при поглощении исчезаем в центре.
        Vector3 end=mark.compress?Vector3.ClampMagnitude(r,1.35f):Vector3.zero;
        return target+Quaternion.AngleAxis(angle,Vector3.up)*Vector3.Lerp(r,end,phase);
    }

    internal void Pickup(Vector3 from,Vector3 fallback,Transform target,Color color)
    {
        Cell(from,color,.16f,1.3f);
        for(int i=0;i<6 && cellCount<cells.Length;i++)
        {
            float a=i*Mathf.PI/3;
            Pull(from+new Vector3(Mathf.Cos(a),.25f*i,Mathf.Sin(a)),fallback,color);
            cells[cellCount-1].destination=target;
        }
        if(cellCount==cells.Length)return;
        Cell(target?Vector3.zero:fallback,color,.12f,1.6f,.2f);
        cells[cellCount-1].attached=target;
    }

    internal void OnBody(Transform body,Vector3 local,Color color)
    {
        if(cellCount==cells.Length)return;
        var group=waves?.Current;
        cells[cellCount++]=new Mark {position=local,attached=body,color=color,group=group,
            size=1.02f,lifetime=group==null ? .46f : ImpactWaves.Fade};
    }

}

public partial class Projectiles
{
    internal ShotEffects Effects => fx;
    internal Color PreviewTint(int index) => a[index].look.core;
    static Vector4 Radiance(Color color,float strength) => new(color.r,color.g,color.b,strength);

    // Небольшой ореол сохраняет читаемость с высоты даже при выключенном Bloom.
    // Не выдаём дополнительные лампы и не умножаем яркость совпадающих ветвей.
    readonly Matrix4x4[] halos=new Matrix4x4[128];
    readonly Vector4[] haloColors=new Vector4[128];
    int haloCount;
    Mesh haloMesh;
    Material haloMaterial;
    MaterialPropertyBlock haloProperties;

    internal void Halo(Vector3 position,float unit,Color color,float diameter,float intensity,bool projectile=false)
    {
        if(haloCount==halos.Length || intensity<.03f)return;
        // Знак включает контур только у летящего снаряда, в том же пакете отрисовки.
        var glow=Radiance(color,projectile ? -intensity : intensity);
        Vector3 point=position*unit;
        for(int i=0;i<haloCount;i++)
        {
            Vector3 previous=halos[i].GetColumn(3);
            if((previous-point).sqrMagnitude>unit*unit)continue;
            if(Mathf.Abs(haloColors[i].w)<intensity)
            {
                haloColors[i]=glow;
                halos[i]=Matrix4x4.TRS(point,Quaternion.identity,Vector3.one*(unit*diameter));
            }
            return;
        }
        haloColors[haloCount]=glow;
        halos[haloCount++]=Matrix4x4.TRS(point,Quaternion.identity,Vector3.one*(unit*diameter));
    }

    void DrawHalos(bool smoke=false)
    {
        if(haloCount==0)return;
        if(!haloMaterial)
        {
            haloMaterial=new Material(Shader.Find("Hidden/ShotHalo")){enableInstancing=true};
            haloMesh=Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            haloProperties=new MaterialPropertyBlock();
        }
        haloProperties.SetFloat("_Range",rangeCamera?1:0);
        haloProperties.SetFloat("_Smoke",smoke?1:0);
        haloProperties.SetVectorArray("_Halo",haloColors);
        Graphics.DrawMeshInstanced(haloMesh,0,haloMaterial,halos,haloCount,haloProperties,
            UnityEngine.Rendering.ShadowCastingMode.Off,false,EffectLayer,rangeCamera);
    }

    ShotAppearance Appearance(P p)
    {
        var r=p.round;
        r.effect=p.effect;
        return ShotAppearance.Resolve(r,library,reg);
    }

    void DrawEffects(VoxelRenderer renderer,ref int n)
    {
        DrawMarks(renderer,fx.flashes,fx.flashCount,ref n);
        DrawPulses();
        fp?.FragmentHalos(this,EffectScale(renderer));
        DrawMarks(renderer,fx.trails,fx.trailCount,ref n);
        DrawMarks(renderer,fx.cells,fx.cellCount,ref n);
        var pair=owner?.lastExchange;
        if(pair!=null && pair.result==null && pair.first.HasValue!=pair.second.HasValue)
        {
            var q=pair.first??pair.second.Value;
            if(w.In(q.x,q.y,q.z) && w.chunkLoaded[w.ChunkOf(w.Idx(q.x,q.y,q.z))])
            {
                if(n==buf.Length){Draw(n,true);n=0;}
                colors[n]=default;
                edges[n]=Radiance(pair.tint,-3);
                buf[n++]=Matrix4x4.TRS(Center(q)*EffectScale(renderer),Quaternion.identity,Vector3.one*EffectScale(renderer)*1.36f);
            }
        }
    }

    void DrawMarks(VoxelRenderer renderer,ShotEffects.Mark[] marks,int length,ref int n)
    {
        float vs=EffectScale(renderer);
        for(int i=0;i<length;i++)
        {
            ref var m=ref marks[i];
            if(m.surface || (m.age<0 && m.group==null) || m.compress && !ReferenceEquals(m.destination,null) && !m.destination)continue;
            float t=Mathf.Max(0,m.age)/m.lifetime, fade=1-t;
            var rotation=Quaternion.identity;
            Vector3 p=m.pull ? ShotEffects.PullPose(m,m.destination?m.destination.position/vs:m.target,out rotation) : m.position;
            if(!ReferenceEquals(m.attached,null))
            {
                if(!m.attached || !m.attached.gameObject.activeInHierarchy)continue;
                p=m.attached.TransformPoint(m.position)/vs;
                rotation=m.attached.rotation;
            }
            var q=Vector3Int.FloorToInt(p);
            if(!w.In(q.x,q.y,q.z) || !w.chunkLoaded[w.ChunkOf(w.Idx(q.x,q.y,q.z))])continue;
            if(marks==fx.trails)
            {
                // Световая нить за снарядом рисуется без растянутых кубов.
                float fade2=fade*fade;
                renderer?.WeaponLight(p-.5f*m.target,m.color,(m.size<.2f?.34f:1.35f)*fade2);
                Streak(p-m.target,p,m.size*3.6f,m.color,-1.34f*fade2);
                continue;
            }
            if(m.light>0)
            {
                renderer?.WeaponLight(p,m.color,m.light*fade*fade*(1+2*t));
                Halo(p,vs,m.color,5+4*m.size,fade*fade*2.35f);
            }
            else if(m.pull || m.attached)
                Halo(p,vs,m.color,m.wire?3.5f:2.7f,fade*.56f);
            if(n==buf.Length){Draw(n,true);n=0;}
            colors[n]=Vector4.zero;
            if(m.wire) edges[n]=Radiance(m.color,-4*fade);
            else cores[n]=Radiance(m.color,m.pull?1+2*fade:(m.light>0?6:3)*fade);
            float size=m.pull || m.group!=null ? 1 : m.size*(m.wire?1:Mathf.Sqrt(fade));
            var scale=Vector3.one*size;
            buf[n++]=Matrix4x4.TRS(p*vs,rotation,scale*vs);
        }
    }
}
