using System;
using System.Collections.Generic;
using UnityEngine;
using V=UnityEngine.Vector3;

internal sealed partial class GrowthMotor
{
    internal float margin,traction=1,Floor,Compression,Height;
    internal V Carry;
    internal readonly List<int> planted=new();

    // Signed distance to the nearest edge of the convex contact polygon.
    [ThreadStatic] static List<Vector2> hullBuffer,contactBuffer;
    [ThreadStatic] static List<int> loadedBuffer;
    [ThreadStatic] static List<float> strengthBuffer;
    static readonly V[] directions={V.up,V.forward,V.back,V.left,V.right,V.down};

    internal static float Margin(List<Vector2> points,Vector2 mass,out Vector2 correction)
    {
        correction=default;
        if(points.Count<3)return -1;
        points.Sort((p,q)=>p.x==q.x?p.y.CompareTo(q.y):p.x.CompareTo(q.x));
        static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        var hull=hullBuffer??=new List<Vector2>();
        hull.Clear();
        for(int pass=0;pass<2;pass++)
        {
            int first=hull.Count;
            for(int i=0;i<points.Count;i++)
            {
                var p=points[pass==0?i:points.Count-1-i];
                while(hull.Count>=first+2 && Cross(hull[^1]-hull[^2],p-hull[^1])<=0)hull.RemoveAt(hull.Count-1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count-1);
        }
        if(hull.Count<3)return -1;
        float result=float.MaxValue;
        for(int i=0;i<hull.Count;i++)
        {
            var a=hull[i];var d=hull[(i+1)%hull.Count]-a;
            float distance=Cross(d,mass-a)/Math.Max(.001f,d.magnitude);
            if(distance>=result)continue;
            result=distance;
            correction=new Vector2(-d.y,d.x).normalized*Mathf.Max(0,-distance);
        }
        return result;
    }

    static float Bottom(Bounds b,V axis)=>V.Dot(b.center,axis)-
        V.Dot(b.extents,new V(Math.Abs(axis.x),Math.Abs(axis.y),Math.Abs(axis.z)));

    // Диапазон хорды плечо–кисть или бедро–стопа при допустимом сгибе.
    // Длина меняется в локте/колене, направление задаёт верхний сустав.
    static void BendRange(GrowthBody.Node a,GrowthBody.Node b,GrowthBody.Node tip,ref float span,out float folded)
    {
        V u=b.pivot-a.pivot,v=tip.pivot-b.pivot;
        int j=tip.hand && a.id>=32 && Mathf.Abs((u+v).x)>.78f*span?1:0;
        V axis=j==1?V.up:V.right;
        float fixedPart=V.Dot(axis,u)*V.Dot(axis,v);
        float phase=Mathf.Atan2(V.Dot(u,V.Cross(axis,v)),V.Dot(u,v)-fixedPart)*Mathf.Rad2Deg;
        float Length(float angle)=>(u+Quaternion.AngleAxis(Mathf.Clamp(angle,b.low[j],b.high[j]),axis)*v).magnitude;
        span=Mathf.Max((u+v).magnitude,Length(phase));
        folded=Mathf.Min(Length(phase+180),Length(phase-180));
    }

    [ThreadStatic] static List<V> planes;
    [ThreadStatic] static List<int> eligibleBuffer;
    [ThreadStatic] static List<Bounds> boneBuffer;
    // Без лимита на число плоскостей. Для 30 концов перебираются все
    // 4060 троек. Дальше равномерно выбираем тройки из всего набора,
    // чтобы одна разветвлённая модель не задерживала смену цикла.
    const int TripleBudget=4096;

    void CandidatePlanes(List<int> eligible,List<V> normals)
    {
        int count=eligible.Count;
        if(count<3)return;
        var extent=new Bounds(ends[eligible[0]].tip.bounds.center,V.zero);
        foreach(int index in eligible)extent.Encapsulate(ends[index].tip.bounds.center);
        var size=extent.size;
        if(size.x==0 || size.y==0 || size.z==0)return;
        long total=(long)count*(count-1)*(count-2)/6;
        int samples=(int)Math.Min(total,TripleBudget);
        int i=2,j=1;
        long first=0;
        for(int sample=0;sample<samples;sample++)
        {
            // Порядковый номер тройки (i,j,k), где k < j < i.
            // Пропускаем целые группы, не обходя все C(n,3) вариантов.
            long rank=samples==1?0:sample*(total-1)/(samples-1);
            while(rank>=first+j)
            {
                first+=j;
                if(++j==i){i++;j=1;}
            }
            int k=(int)(rank-first);
            var a=ends[eligible[i]];var b=ends[eligible[j]];var c=ends[eligible[k]];
            if(a.root==b.root || b.root==c.root || a.root==c.root)continue;
            var p=a.tip.bounds.center;
            var axis=V.Cross(b.tip.bounds.center-p,c.tip.bounds.center-p).normalized;
            if(axis==V.zero)continue;
            bool known=false;
            // Первые шесть направлений осевые, затем добавляем парами ±n.
            for(int d=0;d<normals.Count;d+=d<directions.Length?1:2)
                if(Mathf.Abs(V.Dot(axis,normals[d]))>.995f){known=true;break;}
            if(!known){normals.Add(axis);normals.Add(-axis);}
        }
    }

    void Balance(GrowthBody body)
    {
        var trunk=body.nodes.TryGetValue(body.human?14:AnimalModel.Body,out var rootNode)
            ?rootNode.bounds:envelope;
        var contacts=contactBuffer??=new List<Vector2>();
        var loaded=loadedBuffer??=new List<int>();
        var strengths=strengthBuffer??=new List<float>();
        var normals=planes??=new List<V>();
        normals.Clear();normals.AddRange(directions);
        var eligible=eligibleBuffer??=new List<int>();
        eligible.Clear();
        bool extra=false;
        for(int i=0;i<ends.Count;i++)
        {
            if(ReservedRoot(ends[i].root))continue;
            eligible.Add(i);
            extra|=ends[i].tip.id>=32;
        }
        if(extra)CandidatePlanes(eligible,normals);
        var bones=boneBuffer??=new List<Bounds>();
        bones.Clear();
        if(normals.Count>directions.Length)
            foreach(var n in body.nodes.Values)if(n.present && n.volume>0)bones.Add(n.bounds);

        float best=float.NegativeInfinity;
        planted.Clear();
        float previousLow=0,previousHigh=0;
        for(int plane=0;plane<normals.Count;plane++)
        {
            V dir=normals[plane];
            float floor,top;
            if(plane<directions.Length)
            {
                floor=Bottom(envelope,dir);top=-Bottom(envelope,-dir);
            }
            else if((plane&1)==0)
            {
                // У противоположных нормалей один диапазон проекций.
                floor=float.MaxValue;top=float.MinValue;
                V abs=new V(Mathf.Abs(dir.x),Mathf.Abs(dir.y),Mathf.Abs(dir.z));
                foreach(var bounds in bones)
                {
                    float y=V.Dot(bounds.center,dir),r=V.Dot(bounds.extents,abs);
                    floor=Mathf.Min(floor,y-r);
                    top=Mathf.Max(top,y+r);
                }
                previousLow=floor;previousHigh=top;
            }
            else
            {
                floor=-previousHigh;top=-previousLow;
            }
            float flex=0;
            foreach(var end in ends)
            {
                if(ReservedRoot(end.root) || end.span<=0 || Bottom(end.tip.bounds,dir)>floor+.5f)continue;
                flex=Math.Max(flex,Math.Min(end.span-end.folded,end.span*.34f*(roles?.stance??1)));
            }
            flex=Mathf.Clamp(Bottom(trunk,dir)-floor-.1f,0,Math.Max(0,flex));
            float quality=0;
            contacts.Clear();loaded.Clear();strengths.Clear();
            for(int t=0;t<eligible.Count;t++)
            {
                if(loaded.Count+eligible.Count-t<planted.Count)break;
                int i=eligible[t];
                var (n,root,strength,_,pivot,span,_)=ends[i];
                float gap=Mathf.Max(0,Bottom(n.bounds,dir)-floor);
                float axial=V.Dot(pivot-n.pivot,dir);
                // Конечность с противоположной стороны не проходит сквозь корпус.
                if(Mathf.Abs(dir.x)>.7f && (pivot.x-trunk.center.x)*dir.x>.1f)continue;
                float shortfall=Mathf.Max(0,gap+axial-span);
                if(span<.1f ? gap>.3f+.55f*n.control :
                    gap>flex+.58f*span+.3f || shortfall>flex+.15f || axial<-.25f*span ||
                    axial<.25f*span && gap>.9f+.2f*flex)continue;
                float q=strength/(1+.2f*gap+.35f*shortfall);
                if(span>0)q*=Mathf.Lerp(.48f,1,axial/span);
                int slot=0;
                while(slot<loaded.Count && ends[loaded[slot]].root!=root)slot++;
                if(slot==loaded.Count){loaded.Add(i);strengths.Add(q);}
                else if(q>strengths[slot]){loaded[slot]=i;strengths[slot]=q;}
            }
            if(loaded.Count<planted.Count)continue;
            var pose=Quaternion.FromToRotation(dir,V.up);
            int legs=0,palms=0;
            float power=0,compress=0,required=0;
            for(int i=0;i<loaded.Count;i++)
            {
                var end=ends[loaded[i]];
                var n=end.tip;
                power+=end.power;
                if(end.span>0)
                {
                    float extension=Bottom(n.bounds,dir)-floor+V.Dot(end.pivot-n.pivot,dir);
                    required=Math.Max(required,extension-end.span);
                    compress=Math.Max(compress,extension-end.span*.95f);
                }
                if(n.foot)legs++;
                if(n.hand)palms++;
                quality+=strengths[i];
            }
            float compression=Math.Min(flex,legs==loaded.Count && legs!=1?required:compress);
            // Даже полностью устойчивое основание добавляет не больше
            // 2 × 0,24 балла. Для заведомо худшей позы не строим оболочку.
            float upright=dir==V.up?.1f+.055f*loaded.Count:0;
            if(loaded.Count==planted.Count && quality+.19f*power+.48f+upright<=best)continue;
            var mass=pose*center;
            V carry=center-mass;carry.y=0;
            int order=0;
            // После сгиба центр кисти смещается относительно прямой руки.
            // Проверяем основание той же постановки, которую получит IK.
            foreach(int index in loaded)
            {
                var end=ends[index];
                var n=end.tip;
                var b=n.bounds;
                var p=pose*b.center+carry;
                if(n.hand && end.span>.1f)
                {
                    var arm=end.pivot-n.pivot;
                    var f=new Stance{span=end.span,transverse=n.id>=32 && Mathf.Abs(arm.x)>.78f*end.span,
                        planned=p+(dir==V.up?V.zero:pose*arm*.14f)};
                    f.planned.y=0;
                    p=Spread(ref f,n,pose,pose*end.pivot+carry,default,order++,palms,dir,floor+compression,loaded.Count);
                }
                var x=pose*(V.right*b.extents.x);
                var y=pose*(V.up*b.extents.y);
                var z=pose*(V.forward*b.extents.z);
                if(Mathf.Abs(x.y)>Mathf.Abs(y.y))(x,y)=(y,x);
                if(Mathf.Abs(z.y)>Mathf.Abs(y.y))(z,y)=(y,z);
                p-=y*Mathf.Sign(y.y);
                for(int j=0;j<4;j++)
                {
                    var q=p+x*((j&1)*2-1)+z*((j&2)-1);
                    contacts.Add(new Vector2(q.x,q.z));
                }
            }
            float edge=Margin(contacts,new Vector2(center.x,center.z),out _);
            float score=(quality+.19f*power)/(1+Math.Max(0,-edge)*.55f)+Mathf.Clamp(edge,0,2)*.24f;
            score+=upright;
            if(loaded.Count==planted.Count && score<=best)continue;
            best=score;stability=score;normal=dir;margin=edge;
            footCount=legs;drive=power;
            Compression=compression;
            Floor=floor+Compression;
            Height=top-Floor;
            Pose=pose;
            Carry=center-mass;Carry.y=0;
            planted.Clear();
            foreach(int index in loaded)planted.Add(ends[index].tip.id);
            if(!extra && (legs>=(body.human?2:4) || loaded.Count==ends.Count))break;
        }
        supports=planted.Count;
        angle=V.Angle(normal,V.up);
        coverage=1;
        BakeStance(body);
        // Планы привязаны к выбранной плоскости и хвату. Переоценка
        // силы при обучении и поиск цели не требуют повторного запекания.
        plans?.Clear();
        if(body.SizeFactor>1 || Height*body.scale>20 || roles!=null)
        {
            foreach(var n in body.nodes.Values)
            {
                if(!GrowthEffects.CanAttackWith(body,n))continue;
                var plan=BakeStrike(body,n.id);
                if(plan.id!=0)(plans??=new()).Add(n.id,plan);
            }
        }
    }

    Dictionary<int,StrikePlan> plans;
    internal StrikePlan Plan(int id)
    {
        return plans!=null && plans.TryGetValue(id,out var plan)?plan:default;
    }

    internal static GrowthMotor Reassess(GrowthBody body,GrowthMotor previous,TissueBody tissue=null,Roles roles=null)
        =>Assess(body,tissue,roles??previous?.roles,previous?.tool??false,previous?.rifle??false,
            previous is {tool:true,graftGrip:true}?previous.hand:0);
}
