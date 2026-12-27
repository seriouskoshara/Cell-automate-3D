using System.Collections.Generic;
using UnityEngine;

// Временные следы в мировых координатах. Индексы кольцевого окна
// переиспользуются, поэтому ключом служит основание растения.
internal sealed class GrassPressure
{
    internal readonly struct Contact
    {
        internal readonly Vector3 center, half;
        internal readonly Quaternion inverse;
        internal readonly float radius;
        readonly Vector3 up;
        readonly float verticalExtent;
        readonly bool round;

        internal Contact(Vector3 center,Vector3 half,Quaternion rotation,float unit,bool round)
        {
            this.center=center; this.half=half; this.round=round;
            inverse=Quaternion.Inverse(rotation);
            up=inverse*Vector3.up;
            verticalExtent=round ? half.y :
                Mathf.Abs(up.x)*half.x+Mathf.Abs(up.y)*half.y+Mathf.Abs(up.z)*half.z;
            radius=half.magnitude+1.5f*unit;
        }

        internal float Sample(Vector3 root,float height,float unit,out Vector3 direction)
        {
            direction=Vector3.zero;
            var delta=root-center;
            float min=delta.y,max=min+height;
            if(min>=verticalExtent || max<=-verticalExtent) return 0;
            delta.y=Mathf.Clamp(0,min,max);
            if(delta.sqrMagnitude>radius*radius) return 0;
            float distance;
            if(round)
            {
                delta.y=0;
                distance=delta.magnitude-half.x;
                direction=delta/Mathf.Sqrt(delta.sqrMagnitude+.25f*unit*unit);
            }
            else
            {
                var p=inverse*delta;
                var gap=p-Vector3.Min(half,Vector3.Max(-half,p));
                // У наклонённого ящика ближайшая к стеблю точка может быть
                // ниже центра. Уточняем высоту вдоль стебля в координатах тела.
                for(int i=0;i<3;i++)
                {
                    float y=Mathf.Clamp(delta.y-Vector3.Dot(gap,up),min,max);
                    if(Mathf.Abs(y-delta.y)<.01f*unit) break;
                    p+=up*(y-delta.y);
                    delta.y=y;
                    gap=p-Vector3.Min(half,Vector3.Max(-half,p));
                }
                distance=gap.magnitude;
                var outward=Quaternion.Inverse(inverse)*gap;
                outward.y=0;
                direction=outward/Mathf.Sqrt(outward.sqrMagnitude+.25f*unit*unit);
            }
            float t=Mathf.Clamp01(1-distance/(1.45f*unit));
            return t*t*(3-2*t);
        }
    }

    struct Trace
    {
        internal Vector3 push;
        internal float pressure;
    }
    readonly Dictionary<Vector3Int,Trace> traces=new();
    readonly List<Vector3Int> keys=new();
    readonly HashSet<Vector2Int> columns=new();
    readonly List<Contact> nearby=new();
    internal int Count => keys.Count;

    static Vector2Int Column(Vector3Int p) =>
        new(p.x>>VoxelWorld.ChunkBits,p.z>>VoxelWorld.ChunkBits);

    internal void Clear()
    {
        keys.Clear();
        traces.Clear();
        columns.Clear();
        nearby.Clear();
    }

    internal void Advance(float dt,float recovery)
    {
        if(recovery<=0){ Clear(); return; }
        if(dt<=0) return;
        columns.Clear();
        for(int i=keys.Count-1;i>=0;i--)
        {
            var key=keys[i];
            var trace=traces[key];
            trace.pressure-=dt/recovery;
            if(trace.pressure>0)
            {
                traces[key]=trace;
                columns.Add(Column(key));
            }
            else
            {
                traces.Remove(key);
                keys[i]=keys[keys.Count-1];
                keys.RemoveAt(keys.Count-1);
            }
        }
    }

    internal bool Select(List<Contact> contacts,Bounds bounds,float unit)
    {
        nearby.Clear();
        // Нижняя и верхняя части одного столбика могут лежать в разных чанках.
        bounds.Expand(Vector3.up*(2*VillagePlan.MaxGrassHeight*unit));
        foreach(var c in contacts)
            if(bounds.SqrDistance(c.center)<=c.radius*c.radius) nearby.Add(c);
        return nearby.Count>0 || columns.Contains(Column(Vector3Int.FloorToInt(bounds.center/unit)));
    }

    internal void Apply(ref Matrix4x4 matrix,ref Vector4 wear,float unit,float strength)
    {
        if(nearby.Count==0 && keys.Count==0) return;
        int packed=(int)wear.z,below=packed&255;
        var root=new Vector3(matrix.m03,matrix.m13-.5f*matrix.m11-below*unit,matrix.m23);
        var key=Vector3Int.FloorToInt(root/unit+Vector3.up*.01f);
        bool seen=traces.TryGetValue(key,out var trace);
        float best=trace.pressure;
        foreach(var contact in nearby)
        {
            float amount=contact.Sample(root,(packed>>8)*unit,unit,out var direction);
            if(amount<=best) continue;
            best=amount;
            trace.push=direction;
        }
        if(best<=0) return;
        if(best>trace.pressure)
        {
            if(!seen)
            {
                keys.Add(key);
                columns.Add(Column(key));
            }
            trace.pressure=best;
            traces[key]=trace;
        }
        float amountNow=strength*best*best*(3-2*best);
        float scale=1-.94f*amountNow;
        matrix.m11*=scale;
        matrix.m13=root.y+below*unit*scale+.5f*matrix.m11;
        matrix.m03+=trace.push.x*amountNow*.32f*unit;
        matrix.m23+=trace.push.z*amountNow*.32f*unit;
        // Зарезервированные младшие биты маски стыков нужны только у скруглённых кубов.
        // Трава всегда угловатая. Отрицательная величина затемняет примятый верх.
        wear.z=-amountNow;
    }
}
