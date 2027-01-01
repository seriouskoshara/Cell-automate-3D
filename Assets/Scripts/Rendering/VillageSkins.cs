using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Creature=VillagePopulation.Creature;

// Один проход с рельефом. Активным телам принадлежат их меши и позы,
// горизонту — только облегчённые оболочки за границей загруженных колонок.
internal sealed partial class VillageSkins
{
    readonly List<(Mesh mesh,Matrix4x4 matrix,Vector4 motion)> draws=new();
    readonly MaterialPropertyBlock properties=new();
    static readonly int Motion=Shader.PropertyToID("_SkinMotion");
    internal int Count=>draws.Count;

    // Внешность жителя фиксируется при переписи. Для животных одного
    // вида достаточно одной сетки, размеры каждой особи задаёт матрица.
    readonly Dictionary<(Species kind,int id),Entry> cache=new();
    sealed class Entry
    {
        internal Mesh mesh;
        internal ResidentMorph morph;
        internal int missing,last;
        internal bool Matches(Creature c)=>!c.Person || (missing==c.missing &&
            morph.extra==c.morph.extra && morph.torso==c.morph.torso &&
            morph.legs==c.morph.legs && morph.lungs==c.morph.lungs);
    }

    VillagePopulation source;
    DistantSkin builder;
    Task<DistantSkin> pending;
    Entry building;
    (Species,int) buildingKey;
    Creature next;
    float nearest;
    int frame;
    static (Species,int) Key(Creature c)
    {
        if(c.Person)return (c.kind,c.id);
        int missing=c.missingAnimal;
        foreach(int part in c.cuts)if(part is >=1 and <=16)missing|=1<<part;
        return (c.kind,missing);
    }

    internal void Begin(VillagePopulation population)
    {
        if(source!=population){Dispose();source=population;}
        draws.Clear();
        next=null;
        nearest=float.PositiveInfinity;
        frame++;
        if(pending==null || !pending.IsCompleted)return;
        if(pending.IsFaulted)
        {
            cache.Remove(buildingKey);
            Debug.LogException(pending.Exception);
        }
        else
        {
            builder=pending.Result;
            building.mesh=builder.Upload();
        }
        pending=null;
        building=null;
    }

    internal bool Add(Creature c,float depth,float unit)
    {
        var actor=c.body?.Actor;
        if(actor)
        {
            // Матрицы суставов действуют и у отключённых ближних Renderer.
            // Оружие следует за кистью, отключённые конечности пропускаем.
            int start=draws.Count;
            var parts=actor.Parts;
            for(int i=0;i<parts.Count;i++)
            {
                var r=parts[i];
                if(!r || !r.gameObject.activeInHierarchy)continue;
                var part=r is SkinnedMeshRenderer skin ? skin.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh;
                if(part && part.vertexCount>0)draws.Add((part,r.transform.localToWorldMatrix,default));
            }
            if(draws.Count>start)return true;
        }
        if(!cache.TryGetValue(Key(c),out var entry) || !entry.Matches(c))
        {
            if(pending==null && depth<nearest){nearest=depth;next=c;}
            return false;
        }
        entry.last=frame;
        if(!entry.mesh)return false;
        var facing=c.facing;
        facing.y=0;
        var turn=facing.sqrMagnitude>.0001f ? Quaternion.LookRotation(facing) : Quaternion.Euler(0,c.id*71%360,0);
        var size=Vector3.one*(unit*c.height);
        if(!c.Person)
        {
            size.x=unit*AnimalModel.BodyWidth(c.profile)*c.sizeFactor;
            size.z=unit*AnimalModel.BodyLength(c.profile)*c.sizeFactor;
        }
        float swing=c.drive.sqrMagnitude>.01f || c.path.Count>0 ?
            Mathf.Sin(3.7f*(c.position.x+c.position.z)+c.id) : 0;
        var motion=new Vector4(swing,c.Person?1:0,AnimalModel.Bird(c.kind)?1:0,1);
        draws.Add((entry.mesh,Matrix4x4.TRS(c.position,turn,size),motion));
        return true;
    }

    internal void End()
    {
        if(next==null)return;
        // Не ставим в очередь всю карту при быстром повороте камеры.
        // Один снимок строится независимо от последующих изменений позы.
        var key=Key(next);
        if(cache.Remove(key,out var previous))Object.Destroy(previous.mesh);
        if(cache.Count>=128)
        {
            // Не удаляем сетку, уже отправленную на отрисовку в этом кадре.
            int oldest=frame;
            (Species,int) victim=default;
            foreach(var pair in cache)
                if(pair.Value.last<oldest){oldest=pair.Value.last;victim=pair.Key;}
            if(oldest<frame)
            {
                Object.Destroy(cache[victim].mesh);
                cache.Remove(victim);
            }
        }
        var kind=next.kind;
        var look=next.resident?.look ?? default;
        var morph=next.morph;
        int missing=next.Person ? next.missing : key.Item2;
        var kit=next.Person ? ResidentKit.For(look) : null;
        building=new Entry {morph=morph,missing=missing,last=frame};
        cache.Add(key,building);
        buildingKey=key;
        var worker=builder;
        pending=Task.Run(()=>(worker??new DistantSkin()).Build(kind,look,morph,missing,kit));
        next=null;
    }

    internal void Draw(RasterCommandBuffer cmd,Material sky)
    {
        foreach(var (mesh,matrix,motion) in draws)
        {
            if(!mesh)continue;
            properties.SetVector(Motion,motion);
            cmd.DrawMesh(mesh,matrix,sky,0,2,properties);
        }
    }

    internal void Dispose()
    {
        foreach(var entry in cache.Values)if(entry.mesh)Object.Destroy(entry.mesh);
        cache.Clear();
        draws.Clear();
        // Одна незаконченная работа владеет только управляемым снимком.
        // Новая деревня не переиспользует её буферы или результат.
        source=null;next=null;pending=null;building=null;builder=null;
    }
}
