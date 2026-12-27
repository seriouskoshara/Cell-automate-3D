using UnityEngine;

// В координатах мира. Для картинки не создаются ни клетки, ни физические частицы.
internal sealed class ShotEffects
{
    internal struct Mark
    {
        internal Vector3 position, target;
        internal Color color;
        internal float age, lifetime, size, light;
        internal bool wire, pull;
        internal Transform attached;
    }

    // У вспышек отдельный резерв, чтобы первый большой взрыв не скрыл весь залп.
    internal readonly Mark[] flashes=new Mark[64], trails=new Mark[512], cells=new Mark[768];
    internal int flashCount,trailCount,cellCount;
    int replace;
    internal void Clear()
    {
        System.Array.Clear(cells,0,cellCount);
        flashCount=trailCount=cellCount=replace=0;
    }
    internal void Step(float dt)
    {
        if(dt<=0) return;
        Advance(flashes,ref flashCount,dt);
        Advance(trails,ref trailCount,dt);
        Advance(cells,ref cellCount,dt);
    }
    static void Advance(Mark[] marks,ref int count,float dt)
    {
        for(int i=count-1;i>=0;i--)
        {
            marks[i].age+=dt;
            if(marks[i].age>=marks[i].lifetime)
            {
                marks[i]=marks[--count];
                marks[count]=default;
            }
        }
    }

    internal void Trail(Vector3 pos,Color color,float size)
    {
        int i=trailCount<trails.Length ? trailCount++ : replace++%trails.Length;
        trails[i]=new Mark {position=pos,color=color,size=Mathf.Clamp(size*.85f,.24f,.56f),lifetime=.105f};
    }
    internal void Flash(Vector3 pos,Color color,float size=1,float light=6)
    {
        if(flashCount==flashes.Length)return;
        flashes[flashCount++]=new Mark {position=pos,color=color,size=size,light=light,lifetime=.132f};
    }
    internal void Cell(Vector3 pos,Color color,float duration=.14f,float size=1.018f,float delay=0)
    {
        if(cellCount==cells.Length)return;
        cells[cellCount++]=new Mark {position=pos,color=color,size=size,wire=true,age=-delay,lifetime=duration};
    }
    internal void Pull(Vector3 pos,Vector3 to,Color color)
    {
        if(cellCount==cells.Length)return;
        cells[cellCount++]=new Mark {position=pos,target=to,color=color,size=.62f,pull=true,lifetime=.23f};
    }

    internal void OnBody(Transform body,Vector3 local,Color color)
    {
        if(cellCount==cells.Length)return;
        cells[cellCount++]=new Mark {position=local,attached=body,color=color,wire=true,size=1.044f,lifetime=.46f};
    }

    internal void Outline(Vector3 center,float radius,Color color)
    {
        int n=Mathf.Clamp(Mathf.CeilToInt(radius),1,16);
        for(int i=0;i<24;i++)
        {
            float a=i*Mathf.PI/12;
            var d=new Vector3(Mathf.Round(n*Mathf.Cos(a)),0,Mathf.Round(n*Mathf.Sin(a)));
            Cell(center+d,color,.29f,.65f);
            Cell(center+new Vector3(d.x,d.z,0),color,.29f,.65f);
        }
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

    internal void Halo(Vector3 position,float unit,Color color,float diameter,float intensity)
    {
        if(haloCount==halos.Length || intensity<.03f)return;
        Vector3 point=position*unit;
        for(int i=0;i<haloCount;i++)
        {
            Vector3 previous=halos[i].GetColumn(3);
            if((previous-point).sqrMagnitude>unit*unit)continue;
            if(haloColors[i].w<intensity)
            {
                haloColors[i]=Radiance(color,intensity);
                halos[i]=Matrix4x4.TRS(point,Quaternion.identity,Vector3.one*(unit*diameter));
            }
            return;
        }
        haloColors[haloCount]=Radiance(color,intensity);
        halos[haloCount++]=Matrix4x4.TRS(point,Quaternion.identity,Vector3.one*(unit*diameter));
    }

    void DrawHalos()
    {
        if(haloCount==0)return;
        if(!haloMaterial)
        {
            haloMaterial=new Material(Shader.Find("Hidden/ShotHalo")){enableInstancing=true};
            haloMesh=Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            haloProperties=new MaterialPropertyBlock();
        }
        haloProperties.SetVectorArray("_Halo",haloColors);
        Graphics.DrawMeshInstanced(haloMesh,0,haloMaterial,halos,haloCount,haloProperties,
            UnityEngine.Rendering.ShadowCastingMode.Off,false);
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
        fp?.FragmentHalos(this,renderer.voxelSize);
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
                buf[n++]=Matrix4x4.TRS(Center(q)*renderer.voxelSize,Quaternion.identity,Vector3.one*renderer.voxelSize*1.36f);
            }
        }
    }

    void DrawMarks(VoxelRenderer renderer,ShotEffects.Mark[] marks,int length,ref int n)
    {
        float vs=renderer.voxelSize;
        for(int i=0;i<length;i++)
        {
            ref var m=ref marks[i];
            if(m.age<0)continue;
            float t=m.age/m.lifetime, fade=1-t;
            Vector3 p=m.pull ? Vector3.Lerp(m.position,m.target,t*t) : m.position;
            var rotation=Quaternion.identity;
            if(!ReferenceEquals(m.attached,null))
            {
                if(!m.attached || !m.attached.gameObject.activeInHierarchy)continue;
                p=m.attached.TransformPoint(m.position)/vs;
                rotation=m.attached.rotation;
            }
            var q=Vector3Int.FloorToInt(p);
            if(!w.In(q.x,q.y,q.z) || !w.chunkLoaded[w.ChunkOf(w.Idx(q.x,q.y,q.z))])continue;
            if(m.light>0)
            {
                renderer.WeaponLight(p,m.color,m.light*fade*fade);
                Halo(p,vs,m.color,5+4*m.size,fade*fade*2.35f);
            }
            else if(m.pull || m.attached || (marks==fx.trails && (i&1)==0))
                Halo(p,vs,m.color,m.wire?3.5f:2.7f,fade*.56f);
            if(n==buf.Length){Draw(n,true);n=0;}
            colors[n]=Vector4.zero;
            if(m.wire) edges[n]=Radiance(m.color,-4*fade);
            else cores[n]=Radiance(m.color,(m.light>0?6:3)*fade);
            float size=m.size*(m.wire?1:Mathf.Sqrt(fade));
            buf[n++]=Matrix4x4.TRS(p*vs,rotation,Vector3.one*(vs*size));
        }
    }
}
